import { deflateSync } from 'node:zlib';

const PNG_SIGNATURE = Buffer.from([137, 80, 78, 71, 13, 10, 26, 10]);

const CRC_TABLE = (() => {
  const table = new Uint32Array(256);
  for (let n = 0; n < 256; n++) {
    let c = n;
    for (let k = 0; k < 8; k++) {
      c = (c & 1) !== 0 ? 0xedb88320 ^ (c >>> 1) : c >>> 1;
    }
    table[n] = c >>> 0;
  }
  return table;
})();

function crc32(type: Buffer, data: Buffer): number {
  let c = 0xffffffff;
  for (const byte of type) {
    c = CRC_TABLE[(c ^ byte) & 0xff] ^ (c >>> 8);
  }
  for (const byte of data) {
    c = CRC_TABLE[(c ^ byte) & 0xff] ^ (c >>> 8);
  }
  return (c ^ 0xffffffff) >>> 0;
}

function pngChunk(type: string, payload: Buffer): Buffer {
  const typeBytes = Buffer.from(type, 'ascii');
  if (typeBytes.length !== 4) {
    throw new Error(`Invalid PNG chunk type '${type}'.`);
  }
  const out = Buffer.allocUnsafe(12 + payload.length);
  out.writeUInt32BE(payload.length, 0);
  typeBytes.copy(out, 4);
  payload.copy(out, 8);
  out.writeUInt32BE(crc32(typeBytes, payload), 8 + payload.length);
  return out;
}

/** Encodes a raw tightly packed RGBA raster buffer into a lossless RGBA PNG buffer. */
export function encodePng(raster: { width: number; height: number; data: Buffer | Uint8Array }): Buffer {
  const { width, height, data } = raster;
  if (!Number.isInteger(width) || width <= 0 || !Number.isInteger(height) || height <= 0) {
    throw new Error(`PNG dimensions must be positive integers (got ${width}x${height}).`);
  }
  const expectedBytes = width * height * 4;
  if (data.byteLength !== expectedBytes) {
    throw new Error(`PNG raster buffer length ${data.byteLength} does not match ${width}x${height}x4 (${expectedBytes}).`);
  }

  const ihdr = Buffer.allocUnsafe(13);
  ihdr.writeUInt32BE(width, 0);
  ihdr.writeUInt32BE(height, 4);
  ihdr[8] = 8; // bit depth
  ihdr[9] = 6; // color type RGBA
  ihdr[10] = 0; // compression method
  ihdr[11] = 0; // filter method
  ihdr[12] = 0; // no interlace

  const stride = width * 4;
  const scanlines = Buffer.allocUnsafe(height * (1 + stride));
  const raw = Buffer.isBuffer(data) ? data : Buffer.from(data.buffer, data.byteOffset, data.byteLength);
  for (let y = 0; y < height; y++) {
    const dst = y * (1 + stride);
    scanlines[dst] = 0; // Filter type 0 (None)
    raw.copy(scanlines, dst + 1, y * stride, (y + 1) * stride);
  }

  const idat = deflateSync(scanlines);
  return Buffer.concat([
    PNG_SIGNATURE,
    pngChunk('IHDR', ihdr),
    pngChunk('IDAT', idat),
    pngChunk('IEND', Buffer.alloc(0)),
  ]);
}
