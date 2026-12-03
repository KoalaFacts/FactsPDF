import assert from 'node:assert/strict';
import test from 'node:test';
import { inflateSync } from 'node:zlib';
import { encodePng } from './png.ts';

function readChunks(png: Buffer): { type: string; data: Buffer; crc: number }[] {
  assert.deepEqual(png.subarray(0, 8), Buffer.from([137, 80, 78, 71, 13, 10, 26, 10]));
  const chunks: { type: string; data: Buffer; crc: number }[] = [];
  let offset = 8;
  while (offset < png.length) {
    const length = png.readUInt32BE(offset);
    const type = png.subarray(offset + 4, offset + 8).toString('ascii');
    const data = png.subarray(offset + 8, offset + 8 + length);
    const crc = png.readUInt32BE(offset + 8 + length);
    chunks.push({ type, data, crc });
    offset += 12 + length;
  }
  assert.equal(offset, png.length);
  return chunks;
}

test('encodePng emits valid RGBA PNG chunks and round-trips scanlines', () => {
  const width = 3;
  const height = 2;
  const pixels = Uint8Array.from([
    255, 0, 0, 255,   0, 255, 0, 255,   0, 0, 255, 255,
    10, 20, 30, 128,  40, 50, 60, 255,  70, 80, 90, 0,
  ]);

  const encoded = encodePng({ width, height, data: pixels });
  const chunks = readChunks(encoded);
  assert.deepEqual(chunks.map((c) => c.type), ['IHDR', 'IDAT', 'IEND']);

  const ihdr = chunks[0].data;
  assert.equal(ihdr.readUInt32BE(0), width);
  assert.equal(ihdr.readUInt32BE(4), height);
  assert.equal(ihdr[8], 8);
  assert.equal(ihdr[9], 6);
  assert.equal(chunks[2].data.length, 0);

  const scanlines = inflateSync(chunks[1].data);
  const stride = width * 4;
  assert.equal(scanlines.length, height * (1 + stride));
  assert.equal(scanlines[0], 0);
  assert.deepEqual(scanlines.subarray(1, 1 + stride), Buffer.from(pixels.subarray(0, stride)));
  assert.equal(scanlines[1 + stride], 0);
  assert.deepEqual(scanlines.subarray(2 + stride), Buffer.from(pixels.subarray(stride)));
});

test('encodePng rejects invalid dimensions or mismatched pixel length', () => {
  assert.throws(() => encodePng({ width: 0, height: 1, data: Buffer.alloc(0) }));
  assert.throws(() => encodePng({ width: 2, height: -1, data: Buffer.alloc(0) }));
  assert.throws(() => encodePng({ width: 2, height: 2, data: Buffer.alloc(12) }));
});
