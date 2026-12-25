// A stand-in for the place the versions are published at: the update file and the release files of a made-up version, on
// this computer, signed with a key made for the run. The builds the end-to-end checks drive (Debug, E2E=true) read its
// address and its key from the environment; the app as published only knows its own.
import { createHash, generateKeyPairSync, sign } from 'node:crypto'
import { readFileSync, writeFileSync } from 'node:fs'
import { createServer } from 'node:http'
import { basename } from 'node:path'

/** keyFile: where the public key is written for the app. */
export async function updateServer(keyFile) {
  const { publicKey, privateKey } = generateKeyPairSync('ec', { namedCurve: 'P-256' })
  writeFileSync(keyFile, publicKey.export({ type: 'spki', format: 'pem' }))
  let answer = null
  const files = new Map()
  const server = createServer((request, response) => {
    const name = basename(request.url.split('?')[0])
    const body = name === 'latest.json' ? answer : files.get(name)
    if (!body) { response.writeHead(404); response.end(); return }
    response.writeHead(200, { 'Content-Length': body.length })
    response.end(body)
  })
  await new Promise((resolve) => server.listen(0, '127.0.0.1', resolve))
  const address = `http://127.0.0.1:${server.address().port}/latest.json`
  return {
    env: { PRODUCTIVITYAPP_UPDATE_ADDRESS: address, PRODUCTIVITYAPP_UPDATE_KEY: keyFile },
    /** Publishes a version: paths, by system ("windows-x64"), of its files. */
    publish(version, paths) {
      files.clear()
      const described = Object.entries(paths).sort(([a], [b]) => (a < b ? -1 : 1)).map(([system, path]) => {
        const data = readFileSync(path)
        files.set(basename(path), data)
        return [system, { name: basename(path), size: data.length, sha256: createHash('sha256').update(data).digest('hex') }]
      })
      const signed = `ProductivityApp update\n${version}\n${described.map(([system, f]) => `${system} ${f.name} ${f.size} ${f.sha256}\n`).join('')}`
      const signature = sign('sha256', Buffer.from(signed), { key: privateKey, dsaEncoding: 'ieee-p1363' }).toString('base64')
      answer = Buffer.from(JSON.stringify({ version, files: Object.fromEntries(described), signature }))
    },
    /** Nothing published any more: every address answers 404. */
    withdraw() { answer = null; files.clear() },
    close: () => server.close(),
  }
}
