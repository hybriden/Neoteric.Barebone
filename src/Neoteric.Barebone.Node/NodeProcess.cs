using System.Buffers;
using System.Buffers.Binary;
using System.Diagnostics;
using System.Text;
using Microsoft.Extensions.Logging;

namespace Neoteric.Barebone.Node;

/// <summary>
/// A Node process that renders one component at a time. It is talked to over stdin and stdout: there is no port to
/// protect, and the process ends by itself when the site does.
/// </summary>
internal sealed class NodeProcess : IDisposable
{
    private const int RequestHeader = 8;
    private const int ResponseHeader = 5;

    private static readonly string Script = ReadScript();

    private readonly Process _process;
    private readonly Stream _input;
    private readonly Stream _output;
    private readonly Timer _deadline;
    private volatile bool _timedOut;

    private NodeProcess(Process process, ILogger logger)
    {
        _process = process;
        _input = process.StandardInput.BaseStream;
        _output = process.StandardOutput.BaseStream;
        _deadline = new Timer(_ =>
        {
            _timedOut = true;
            Kill();
        });

        process.ErrorDataReceived += (_, line) =>
        {
            if (!string.IsNullOrEmpty(line.Data))
                Log.NodeOutput(logger, line.Data);
        };
        process.BeginErrorReadLine();
    }

    /// <summary>Starts Node and waits until it has loaded the entry.</summary>
    public static NodeProcess Start(NodeOptions options, string contentRoot, bool isDevelopment, ILogger logger)
    {
        var start = new ProcessStartInfo(options.NodePath)
        {
            WorkingDirectory = contentRoot,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardErrorEncoding = Encoding.UTF8,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        foreach (var argument in options.NodeArguments)
            start.ArgumentList.Add(argument);
        start.ArgumentList.Add("--input-type=module");
        start.ArgumentList.Add("--eval");
        start.ArgumentList.Add(Script);

        start.Environment["BAREBONE_ENTRY"] = new Uri(Path.GetFullPath(options.Entry, contentRoot)).AbsoluteUri;
        start.Environment.TryAdd("NODE_ENV", isDevelopment ? "development" : "production");

        var process = new NodeProcess(Process.Start(start)!, logger);
        try
        {
            process.ReadResponse(options.StartTimeout);
            return process;
        }
        catch
        {
            process.Dispose();
            throw;
        }
    }

    /// <summary>Renders a component.</summary>
    /// <exception cref="NodeRenderException">The component failed. The process is fine.</exception>
    /// <exception cref="TimeoutException">The component took too long. The process is gone.</exception>
    /// <exception cref="IOException">The process died.</exception>
    public string Render(ComponentView view, TimeSpan timeout)
    {
        var props = view.Props.Utf8Json.Span;
        var componentLength = Encoding.UTF8.GetByteCount(view.Component);
        var length = checked(RequestHeader + componentLength + props.Length);

        var request = ArrayPool<byte>.Shared.Rent(length);
        try
        {
            BinaryPrimitives.WriteInt32LittleEndian(request, componentLength);
            BinaryPrimitives.WriteInt32LittleEndian(request.AsSpan(4), props.Length);
            Encoding.UTF8.GetBytes(view.Component, request.AsSpan(RequestHeader));
            props.CopyTo(request.AsSpan(RequestHeader + componentLength));

            return ReadResponse(timeout, request.AsSpan(0, length));
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(request);
        }
    }

    public void Dispose()
    {
        _deadline.Dispose();
        Kill();
        _process.Dispose();
    }

    private string ReadResponse(TimeSpan timeout, ReadOnlySpan<byte> request = default)
    {
        // Reading and writing block, but both fail as soon as the process is killed.
        _deadline.Change(timeout, Timeout.InfiniteTimeSpan);
        try
        {
            if (!request.IsEmpty)
            {
                _input.Write(request);
                _input.Flush();
            }

            Span<byte> header = stackalloc byte[ResponseHeader];
            _output.ReadExactly(header);

            var text = ReadText(BinaryPrimitives.ReadInt32LittleEndian(header[1..]));
            return header[0] == 0 ? text : throw new NodeRenderException(text);
        }
        catch (IOException) when (_timedOut)
        {
            throw new TimeoutException($"Node did not answer within {timeout.TotalMilliseconds:0} ms.");
        }
        finally
        {
            _deadline.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        }
    }

    private string ReadText(int length)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(length);
        try
        {
            _output.ReadExactly(buffer, 0, length);
            return Encoding.UTF8.GetString(buffer, 0, length);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private void Kill()
    {
        try
        {
            _process.Kill(entireProcessTree: true);
        }
        catch (Exception exception) when (exception is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // It is already gone, or on its way.
        }
    }

    private static string ReadScript()
    {
        using var stream = typeof(NodeProcess).Assembly.GetManifestResourceStream("worker.mjs")!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
