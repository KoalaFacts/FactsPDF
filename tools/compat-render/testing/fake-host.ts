import { appendFileSync } from 'node:fs';

interface Request {
  id: string;
  html: string;
}

const pidFile = process.argv[2];
if (pidFile) appendFileSync(pidFile, `${process.pid}\n`);

let buffer = '';
process.stdin.setEncoding('utf8');
process.stdin.on('data', (chunk: string) => {
  buffer += chunk;
  while (true) {
    const newline = buffer.indexOf('\n');
    if (newline < 0) break;
    const line = buffer.slice(0, newline).trim();
    buffer = buffer.slice(newline + 1);
    if (!line) continue;
    const request: Request = JSON.parse(line);
    switch (request.html) {
      case 'pdf':
        process.stdout.write(`${JSON.stringify({ id: request.id, pdf: 'JVBERi0=' })}\n`);
        break;
      case 'refuse':
        process.stdout.write(`${JSON.stringify({ id: request.id, code: 'FPDF1202', message: 'unsupported' })}\n`);
        break;
      case 'die':
        process.exit(134);
      case 'hang':
        break;
      case 'noise':
        process.stdout.write(`not json\n${JSON.stringify({ id: request.id, pdf: 'JVBERi0=' })}\n`);
        break;
      case 'trailing':
        process.stdout.write(`${JSON.stringify({ id: request.id, pdf: 'JVBERi0=' })}\nextra`);
        break;
      case 'delayed-trailing':
        process.stdout.write(`${JSON.stringify({ id: request.id, pdf: 'JVBERi0=' })}\n`);
        setTimeout(() => process.stdout.write('extra'), 25);
        break;
      case 'wrong-id':
        process.stdout.write(`${JSON.stringify({ id: 'wrong', pdf: 'JVBERi0=' })}\n`);
        break;
      case 'chunked': {
        const encoded = Buffer.from(request.id.repeat(4096)).toString('base64');
        const payload = `${JSON.stringify({ id: request.id, pdf: encoded })}\n`;
        const half = Math.floor(payload.length / 2);
        process.stdout.write(payload.slice(0, half));
        setTimeout(() => process.stdout.write(payload.slice(half)), 15);
        break;
      }
      default:
        process.stdout.write(`${JSON.stringify({ id: request.id, crash: `unexpected test html: ${request.html}` })}\n`);
        break;
    }
  }
});
