using System.Buffers;
using System.Buffers.Binary;
using System.Diagnostics;
using System.Text;
using Microsoft.Extensions.Logging;

namespace Neoteric.Barebone.Node;

/// <summary>
/// A Node process that renders components, one at a time and in the order they are written. It is talked to over stdin
/// and stdout: there is no port to protect, and the process ends by itself when the site does.
/// </summary>
/// <remarks>Reading and writing block, and may happen at the same time. Both fail as soon as the process is killed.</remarks>
internal sealed class NodeProcess : IDisposable
{
    private const int Header = 12;
    private const int BufferSize = 64 * 1024;

    private static readonly string Script = ReadScript();

    private readonly Process _process;
    private readonly Stream _input;
    private readonly Stream _output;

    // What has been read, but not returned yet.
    private byte[] _buffer = new byte[BufferSize];
    private int _start;
    private int _end;

    // Every answer has to carry the number of the render it is taken for, so that no visitor can ever get what was meant
    // for another, whatever a component manages to write to stdout.
    private uint _written;
    private uint _read;

    private NodeProcess(Process process, ILogger logger)
    {
        _process = process;
        _input = process.StandardInput.BaseStream;
        _output = process.StandardOutput.BaseStream;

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
        var timedOut = false;
        try
        {
            using var deadline = new Timer(_ =>
            {
                timedOut = true;
                process.Kill();
            }, null, options.StartTimeout, Timeout.InfiniteTimeSpan);

            process.Read();
            return process;
        }
        catch (Exception exception)
        {
            process.Dispose();
            if (timedOut)
                throw new TimeoutException($"Node did not start within {options.StartTimeout.TotalMilliseconds:0} ms.", exception);
            throw;
        }
    }

    /// <summary>Asks for components to be rendered. Only one thread at a time may write.</summary>
    /// <exception cref="IOException">The process died.</exception>
    public void Write(ReadOnlySpan<RenderJob> jobs)
    {
        var size = 0;
        foreach (var job in jobs)
            size = checked(size + Header + Encoding.UTF8.GetMaxByteCount(job.View.Component.Length) + job.View.Props.Utf8Json.Length);

        var buffer = ArrayPool<byte>.Shared.Rent(size);
        try
        {
            var length = 0;
            foreach (var job in jobs)
            {
                var request = buffer.AsSpan(length);
                var props = job.View.Props.Utf8Json.Span;
                var componentLength = Encoding.UTF8.GetBytes(job.View.Component, request[Header..]);

                BinaryPrimitives.WriteUInt32LittleEndian(request, ++_written);
                BinaryPrimitives.WriteInt32LittleEndian(request[4..], componentLength);
                BinaryPrimitives.WriteInt32LittleEndian(request[8..], props.Length);
                props.CopyTo(request[(Header + componentLength)..]);
                length += Header + componentLength + props.Length;
            }

            _input.Write(buffer, 0, length);
            _input.Flush();
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    /// <summary>Waits for the next HTML. Only one thread at a time may read.</summary>
    /// <exception cref="NodeRenderException">The component failed. The process is fine.</exception>
    /// <exception cref="IOException">The process died, or cannot be trusted any more.</exception>
    public string Read()
    {
        Fill(Header);
        var header = _buffer.AsSpan(_start, Header);
        var id = BinaryPrimitives.ReadUInt32LittleEndian(header);
        var status = BinaryPrimitives.ReadUInt32LittleEndian(header[4..]);
        var length = BinaryPrimitives.ReadInt32LittleEndian(header[8..]);

        if (id != _read++ || status > 1 || length < 0)
            throw new InvalidDataException("Something other than Barebone has written to Node's stdout.");

        Fill(checked(Header + length));
        var text = Encoding.UTF8.GetString(_buffer, _start + Header, length);
        _start += Header + length;

        return status == 0 ? text : throw new NodeRenderException(text);
    }

    public void Kill()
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

    public void Dispose()
    {
        Kill();
        _process.Dispose();
    }

    /// <summary>Reads until there are this many bytes in the buffer.</summary>
    private void Fill(int count)
    {
        if (_start == _end)
        {
            _start = _end = 0;
            if (_buffer.Length > 16 * BufferSize)
                _buffer = new byte[BufferSize];
        }

        if (_start + count > _buffer.Length)
        {
            var target = count > _buffer.Length ? new byte[Math.Max(count, _buffer.Length * 2)] : _buffer;
            Buffer.BlockCopy(_buffer, _start, target, 0, _end - _start);
            (_buffer, _start, _end) = (target, 0, _end - _start);
        }

        while (_end - _start < count)
        {
            var read = _output.Read(_buffer, _end, _buffer.Length - _end);
            _end += read > 0 ? read : throw new EndOfStreamException("Node has stopped.");
        }
    }

    private static string ReadScript()
    {
        using var stream = typeof(NodeProcess).Assembly.GetManifestResourceStream("worker.mjs")!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
