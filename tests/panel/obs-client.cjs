// Fala com um OBS de verdade por fora do MeuDeck, para conferir o que aconteceu dentro dele.
const crypto = require('node:crypto');

const hash = (text) => crypto.createHash('sha256').update(text).digest('base64');

class ObsClient {
  #socket;
  #pending = new Map();
  #lastId = 0;

  static connect(password, port = 4455) {
    const client = new ObsClient();
    return new Promise((resolve, reject) => {
      const socket = client.#socket = new WebSocket(`ws://127.0.0.1:${port}`, 'obswebsocket.json');
      socket.onclose = ({ code, reason }) => reject(new Error(`O OBS fechou a conexão: ${code} ${reason}`));
      socket.onmessage = ({ data }) => {
        const { op, d } = JSON.parse(data);
        if (op === 0) {
          const { salt, challenge } = d.authentication;
          socket.send(JSON.stringify({ op: 1, d: { rpcVersion: 1, authentication: hash(hash(password + salt) + challenge) } }));
        } else if (op === 2) resolve(client);
        else if (op === 7) client.#pending.get(d.requestId)(d);
      };
    });
  }

  request(requestType, requestData) {
    const requestId = String(++this.#lastId);
    return new Promise((resolve, reject) => {
      this.#pending.set(requestId, ({ requestStatus, responseData }) =>
        (requestStatus.result ? resolve(responseData) : reject(new Error(`${requestType}: ${requestStatus.comment}`))));
      this.#socket.send(JSON.stringify({ op: 6, d: { requestType, requestId, requestData } }));
    });
  }

  close() {
    this.#socket.onclose = null;
    this.#socket.close();
  }
}

module.exports = { ObsClient };
