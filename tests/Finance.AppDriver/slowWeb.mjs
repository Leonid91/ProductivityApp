// A slow connection to the Internet, for the app under test: a proxy that passes everything on, each answer late and all
// of them sharing a few bytes a second.
import { createServer } from 'node:http'
import { connect } from 'node:net'

/** speed: bytes a second for every download together; delay: milliseconds before each connection opens. */
export function slowWeb({ speed, delay }) {
  const sockets = new Set()
  const waiting = []
  let received = 0
  // Ten times a second, each connection that has something gets its share.
  const clock = setInterval(() => {
    let left = speed / 10
    for (let n = waiting.length; n > 0 && left > 0; n--) {
      const next = waiting.shift()
      const part = next.bytes.subarray(0, Math.max(1, Math.min(left, Math.ceil(speed / 10 / n))))
      next.to.write(part)
      left -= part.length
      received += part.length
      next.bytes = next.bytes.subarray(part.length)
      if (next.bytes.length > 0) waiting.push(next)
      else next.done()
    }
  }, 100)
  const keep = (s) => { sockets.add(s); s.on('close', () => sockets.delete(s)); s.on('error', () => s.destroy()) }
  const server = createServer((_, answer) => { answer.writeHead(501); answer.end() })
  server.on('connect', (request, client, head) => {
    keep(client)
    const [host, port] = request.url.split(':')
    setTimeout(() => {
      const site = connect(Number(port), host, () => { client.write('HTTP/1.1 200 OK\r\n\r\n'); site.write(head); client.pipe(site) })
      keep(site)
      let whole = false
      site.on('data', (bytes) => { site.pause(); waiting.push({ bytes, to: client, done: () => { site.resume(); if (whole) client.end() } }) })
      // What it sent last may still be waiting for its share.
      site.on('close', () => { whole = true; if (!waiting.some((w) => w.to === client)) client.end() })
      client.on('close', () => site.destroy())
    }, delay)
  })
  return new Promise((ready) => server.listen(0, '127.0.0.1', () => ready({
    address: `http://127.0.0.1:${server.address().port}`,
    received: () => received,
    close: () => { clearInterval(clock); for (const s of sockets) s.destroy(); server.close() },
  })))
}
