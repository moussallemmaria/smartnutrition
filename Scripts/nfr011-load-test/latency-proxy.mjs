// NFR-011: adds a fixed delay between the local API and the local database, like a database in another region.
// node latency-proxy.mjs <listen port> <database port> <delay in ms, each way>
import net from 'node:net';
const [listen, target, delay] = process.argv.slice(2).map(Number);
const pump = (from, to) => {
  from.on('data', (chunk) => setTimeout(() => to.writable && to.write(chunk), delay));
  from.on('end', () => setTimeout(() => to.end(), delay));
  from.on('error', () => to.destroy());
};
net.createServer((client) => {
  const server = net.connect(target, '127.0.0.1');
  client.setNoDelay(true); server.setNoDelay(true);
  pump(client, server); pump(server, client);
}).listen(listen, '127.0.0.1');
