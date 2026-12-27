// Runs in Node. Reads renders from stdin and answers them in order on stdout; see NodeProcess.cs for the other end.
//   Request:  uint32 id, uint32 component length, uint32 props length, component, props (JSON)
//   Response: uint32 id, uint32 status (0 = ok, 1 = failed), uint32 length, HTML or error
import { writeSync } from 'node:fs';
import { syncBuiltinESMExports } from 'node:module';

const Ok = 0;
const Failed = 1;
const Header = 12;
const BufferSize = 256 * 1024;
const MaxDelay = 0.5; // Milliseconds

// stdout belongs to the protocol. Whatever components log goes to stderr, which ends up in the site's log.
Object.defineProperty(process, 'stdout', { configurable: true, enumerable: true, get: () => process.stderr });
syncBuiltinESMExports();

let output = Buffer.allocUnsafeSlow(BufferSize);
let pending = 0;

function respond(id, status, text) {
    // No UTF-16 unit takes more than three bytes.
    const needed = pending + Header + text.length * 3;
    if (needed > output.length) {
        const larger = Buffer.allocUnsafeSlow(needed);
        output.copy(larger, 0, 0, pending);
        output = larger;
    }

    const length = output.write(text, pending + Header);
    output.writeUInt32LE(id, pending);
    output.writeUInt32LE(status, pending + 4);
    output.writeUInt32LE(length, pending + 8);
    pending += Header + length;
}

// Straight to the pipe, since a stream would cost more than parsing the props does. The other end is always reading.
function flush() {
    for (let sent = 0; sent < pending;) sent += writeSync(1, output, sent, pending - sent);
    pending = 0;
    if (output.length > 4 * BufferSize) output = Buffer.allocUnsafeSlow(BufferSize);
}

const describe = error => String(error?.stack ?? error);

let render;
try {
    const entry = await import(process.env.BAREBONE_ENTRY);
    render = entry.render ?? entry.default?.render ?? entry.default;
    if (typeof render !== 'function') throw new Error('The entry does not export a function named render.');
    respond(0, Ok, '');
} catch (error) {
    respond(0, Failed, describe(error));
}
flush();

if (typeof render === 'function') {
    let chunks = [];
    let received = 0;
    let expected = Header;
    let busy = false;

    // The stream ends when the site stops, however abruptly, and then this process has nothing left to do.
    process.stdin.on('end', () => process.exit());

    process.stdin.on('data', chunk => {
        chunks.push(chunk);
        received += chunk.length;
        if (!busy && received >= expected) renderReceived();
    });

    // One at a time, also when a render is asynchronous: components may keep state in their modules.
    async function renderReceived() {
        busy = true;
        let since = performance.now();

        while (received >= expected) {
            const request = chunks.length > 1 ? Buffer.concat(chunks) : chunks[0];
            chunks = [request];

            const props = Header + request.readUInt32LE(4);
            const end = props + request.readUInt32LE(8);
            if (received < end) {
                expected = end;
                break;
            }

            chunks = received > end ? [request.subarray(end)] : [];
            received -= end;
            expected = Header;

            const id = request.readUInt32LE(0);
            try {
                let html = render(request.toString('utf8', Header, props), JSON.parse(request.toString('utf8', props, end)));
                if (typeof html?.then === 'function') {
                    flush();
                    html = await html;
                }
                respond(id, Ok, html == null ? '' : String(html));
            } catch (error) {
                respond(id, Failed, describe(error));
            }

            // Quick renders share a write. Slow ones do not keep the others waiting.
            if (performance.now() - since > MaxDelay) {
                flush();
                since = performance.now();
            }
        }

        flush();
        busy = false;
    }
} else {
    process.stdin.destroy();
}
