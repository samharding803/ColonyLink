// Talks to the Colony Link mod inside RimWorld. Only this computer is ever contacted.
'use strict';
const fs = require('fs');
const http = require('http');
const os = require('os');
const path = require('path');

const folder = process.env.COLONYLINK_DIR
  || path.join(process.env.LOCALAPPDATA || path.join(os.homedir(), '.local', 'share'), 'ColonyLink');

function readLink() {
  let text;
  try {
    text = fs.readFileSync(path.join(folder, 'link.json'), 'utf8');
  } catch {
    throw new Error('RimWorld is not running, or the Colony Link mod is off.');
  }
  const link = JSON.parse(text);
  if (!Number.isInteger(link.port) || typeof link.token !== 'string') throw new Error('The link file is damaged; restart RimWorld.');
  return link;
}

/** Sends one request to the game and returns its answer as text. */
function send(body, timeoutMs = 118000) {
  const link = readLink();
  if (process.env.COLONYLINK_SCOPE) body = { ...body, scope: process.env.COLONYLINK_SCOPE };
  const data = Buffer.from(JSON.stringify(body), 'utf8');
  return new Promise((resolve, reject) => {
    const req = http.request({
      host: '127.0.0.1', port: link.port, path: '/run', method: 'POST', timeout: timeoutMs,
      headers: { 'Content-Type': 'application/json', 'Content-Length': data.length, 'X-Colony-Link': link.token },
    }, (res) => {
      const parts = [];
      res.on('data', (p) => parts.push(p));
      res.on('error', reject);
      res.on('end', () => resolve(Buffer.concat(parts).toString('utf8')));
    });
    req.on('timeout', () => req.destroy(new Error('RimWorld did not answer in time. Read the state before repeating an order.')));
    req.on('error', (e) => reject(e.code === 'ECONNREFUSED'
      ? new Error('RimWorld is not running, or the Colony Link mod is off.') : e));
    req.end(data);
  });
}

/** The end of the game's own log file. It also works after a crash. The Windows user name is left out. */
function tailLog(lines, find) {
  let file;
  try { file = JSON.parse(fs.readFileSync(path.join(folder, 'log.json'), 'utf8')).log; } catch { throw new Error('The game has not run with Colony Link yet.'); }
  if (typeof file !== 'string' || !/\.(log|txt)$/i.test(file)) throw new Error('The place of the game log is not known.');
  const size = fs.statSync(file).size, start = Math.max(0, size - 2000000);
  const buffer = Buffer.alloc(size - start), handle = fs.openSync(file, 'r');
  try { fs.readSync(handle, buffer, 0, buffer.length, start); } finally { fs.closeSync(handle); }
  let list = buffer.toString('utf8').split(/\r?\n/);
  if (find) list = list.filter((l) => l.toLowerCase().includes(find.toLowerCase()));
  return list.slice(-lines).join('\n').split(os.homedir()).join('~').slice(-20000);
}

/** Reads a picture the mod just made. Only files in its own pictures folder are ever opened. */
function readPicture(file) {
  const dir = path.join(folder, 'pictures');
  if (path.dirname(path.resolve(file)) !== path.resolve(dir)) throw new Error('That is not a game picture.');
  return { data: fs.readFileSync(file).toString('base64'), mimeType: /\.jpg$/i.test(file) ? 'image/jpeg' : 'image/png' };
}

module.exports = { send, tailLog, readPicture, folder };
