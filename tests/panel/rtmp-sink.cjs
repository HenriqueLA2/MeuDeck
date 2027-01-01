// Um site de lives de mentira: aceita a transmissão (RTMP) neste próprio PC e joga tudo fora.
// Uso: node rtmp-sink.cjs [porta]
const net = require('node:net');

const HANDSHAKE = 1536;
const CHUNK = 128;
const SET_CHUNK_SIZE = 1;
const COMMAND = 20;

/** Um valor no formato AMF0, o das mensagens de comando. */
function encode(value) {
  if (value === null) return Buffer.from([5]);
  if (typeof value === 'number') {
    const bytes = Buffer.alloc(9);
    bytes.writeDoubleBE(value, 1);
    return bytes;
  }
  if (typeof value === 'string') return Buffer.concat([Buffer.from([2]), encodeText(value)]);
  return Buffer.concat([Buffer.from([3]), ...Object.entries(value).flatMap(([key, item]) => [encodeText(key), encode(item)]), Buffer.from([0, 0, 9])]);
}

function encodeText(text) {
  const bytes = Buffer.from(text);
  const length = Buffer.alloc(2);
  length.writeUInt16BE(bytes.length);
  return Buffer.concat([length, bytes]);
}

/** Um comando inteiro, cortado nos pedaços de 128 bytes que o outro lado espera. */
function createCommand(stream, ...values) {
  const body = Buffer.concat(values.map(encode));
  const header = Buffer.alloc(12);
  header[0] = 3;
  header.writeUIntBE(body.length, 4, 3);
  header[7] = COMMAND;
  header.writeUInt32LE(stream, 8);
  const parts = [header];
  for (let i = 0; i < body.length; i += CHUNK) {
    if (i > 0) parts.push(Buffer.from([0xc3]));
    parts.push(body.subarray(i, i + CHUNK));
  }
  return Buffer.concat(parts);
}

const ok = (code) => ({ level: 'status', code, description: 'ok' });
const REPLIES = {
  connect: (turn) => createCommand(0, '_result', turn, { capabilities: 31 }, { ...ok('NetConnection.Connect.Success'), objectEncoding: 0 }),
  createStream: (turn) => createCommand(0, '_result', turn, null, 1),
  publish: () => createCommand(1, 'onStatus', 0, null, ok('NetStream.Publish.Start')),
};

/** Tira uma mensagem de cada vez do que chegou. Som e imagem passam por aqui só para achar o começo da seguinte. */
class Reader {
  #data = Buffer.alloc(0);
  #channels = new Map();
  #chunkSize = CHUNK;

  push(piece) { this.#data = Buffer.concat([this.#data, piece]); }

  take(length) {
    if (this.#data.length < length) return null;
    const taken = this.#data.subarray(0, length);
    this.#data = this.#data.subarray(length);
    return taken;
  }

  /** Devolve { type, body }, ou nada enquanto ela não estiver inteira. */
  next() {
    while (this.#data.length > 0) {
      const id = this.#data[0] & 63;
      let position = id === 0 ? 2 : id === 1 ? 3 : 1; // canais altos ocupam mais um ou dois bytes
      const format = this.#data[0] >> 6;
      const headerSize = [11, 7, 3, 0][format];
      if (this.#data.length < position + headerSize) return null;

      const key = this.#data.subarray(0, position).toString('hex').slice(1);
      const channel = { length: 0, type: 0, isLong: false, body: Buffer.alloc(0), ...this.#channels.get(key) };
      if (format < 3) channel.isLong = this.#data.readUIntBE(position, 3) === 0xffffff;
      if (format < 2) [channel.length, channel.type] = [this.#data.readUIntBE(position + 3, 3), this.#data[position + 6]];
      position += headerSize + (channel.isLong ? 4 : 0);
      const size = Math.min(this.#chunkSize, channel.length - channel.body.length);
      if (this.#data.length < position + size) return null;

      const body = Buffer.concat([channel.body, this.#data.subarray(position, position + size)]);
      this.#data = this.#data.subarray(position + size);
      const isWhole = body.length === channel.length;
      this.#channels.set(key, { ...channel, body: isWhole ? Buffer.alloc(0) : body });
      if (!isWhole) continue;
      if (channel.type === SET_CHUNK_SIZE) this.#chunkSize = body.readUInt32BE();
      else return { type: channel.type, body };
    }
    return null;
  }
}

net.createServer((socket) => {
  const reader = new Reader();
  let handshakes = 0;
  socket.on('error', () => {}); // o OBS fechou no meio
  socket.on('data', (piece) => {
    reader.push(piece);
    if (handshakes === 0) {
      const hello = reader.take(1 + HANDSHAKE);
      if (!hello) return;
      socket.write(Buffer.concat([Buffer.from([3]), Buffer.alloc(HANDSHAKE), hello.subarray(1)]));
      handshakes++;
    }
    if (handshakes === 1) {
      if (!reader.take(HANDSHAKE)) return;
      handshakes++;
    }
    for (let message = reader.next(); message; message = reader.next()) {
      if (message.type !== COMMAND) continue;
      const name = message.body.subarray(3, 3 + message.body.readUInt16BE(1)).toString();
      const turn = message.body.readDoubleBE(4 + name.length);
      if (REPLIES[name]) socket.write(REPLIES[name](turn));
    }
  });
}).listen(Number(process.argv[2] ?? 1935), '127.0.0.1', () => console.log('Esperando uma live.'));
