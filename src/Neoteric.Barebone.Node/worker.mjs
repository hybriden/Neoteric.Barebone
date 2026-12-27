// Runs in Node. Reads one render at a time from stdin and answers on stdout; see NodeProcess.cs for the other end.
//   Request:  uint32 component length, uint32 props length, component, props (JSON)
//   Response: uint8 status (0 = ok, 1 = failed), uint32 length, HTML or error

const Ok = 0;
const Failed = 1;

const write = process.stdout.write.bind(process.stdout);

// stdout belongs to the protocol. Whatever components log goes to stderr, which ends up in the site's log.
process.stdout.write = process.stderr.write.bind(process.stderr);

function respond(status, text) {
    const length = Buffer.byteLength(text);
    const response = Buffer.allocUnsafe(5 + length);
    response.writeUInt8(status, 0);
    response.writeUInt32LE(length, 1);
    response.write(text, 5);
    write(response);
}

const describe = error => String(error?.stack ?? error);

let render;
try {
    const entry = await import(process.env.BAREBONE_ENTRY);
    render = entry.render ?? entry.default?.render ?? entry.default;
    if (typeof render !== 'function') throw new Error('The entry does not export a function named render.');
} catch (error) {
    respond(Failed, describe(error));
    process.stdin.destroy();
}

if (typeof render === 'function') {
    respond(Ok, '');

    let chunks = [];
    let received = 0;
    let expected = 8;

    // The stream ends when the site stops, however abruptly, and then this process has nothing left to do.
    process.stdin.on('end', () => process.exit());

    process.stdin.on('data', chunk => {
        chunks.push(chunk);
        received += chunk.length;
        if (received < expected) return;

        if (chunks.length > 1) chunks = [Buffer.concat(chunks)];
        const request = chunks[0];
        const propsStart = 8 + request.readUInt32LE(0);
        expected = propsStart + request.readUInt32LE(4);
        if (received < expected) return;

        chunks = [];
        received = 0;
        expected = 8;
        handle(request.toString('utf8', 8, propsStart), request.toString('utf8', propsStart));
    });
}

async function handle(component, props) {
    try {
        const html = await render(component, JSON.parse(props));
        respond(Ok, html == null ? '' : String(html));
    } catch (error) {
        respond(Failed, describe(error));
    }
}
