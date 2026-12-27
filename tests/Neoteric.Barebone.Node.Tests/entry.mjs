// Stands in for a server bundle. Each "component" misbehaves in its own way.
import { writeSync } from 'node:fs';
import { stdout } from 'node:process';

let renders = 0;

const components = {
    Echo: props => `<p>${props.text}</p>`,
    Count: () => `${process.pid}:${++renders}`,
    Async: async props => { await new Promise(resolve => setTimeout(resolve, 20)); return props.text; },
    Slow: () => { const end = Date.now() + 200; while (Date.now() < end); return `${process.pid}:${++renders}`; },
    Chatty: () => { console.log('from console.log'); process.stdout.write('from stdout\n'); return 'ok'; },
    Imported: () => { stdout.write('from imported stdout\n'); return 'ok'; },
    Rogue: () => { writeSync(1, 'x'.repeat(100)); return 'ok'; },
    ExitSoon: () => { setTimeout(() => process.exit(1), 50); return `${process.pid}:soon`; },
    Broken: () => { throw new Error('Component is broken'); },
    Endless: () => { for (;;); },
    Exit: () => process.exit(1),
    Nothing: () => null,
    Environment: () => process.env.NODE_ENV
};

export const render = (component, props) => components[component](props);
