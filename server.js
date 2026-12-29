// 누구구구: Node 서버 (정적 파일 + WebSocket). 게임 규칙은 game-core.js 에 있다.
import http from 'http';
import fs from 'fs';
import path from 'path';
import { fileURLToPath } from 'url';
import { WebSocketServer } from 'ws';
import { newPlayer, handleRaw, onClose } from './game-core.js';

const DIR = path.dirname(fileURLToPath(import.meta.url));
const PORT = Number(process.env.PORT) || 3000;

// ---------- 정적 파일 ----------
const MIME = { '.html': 'text/html; charset=utf-8', '.js': 'text/javascript; charset=utf-8', '.css': 'text/css; charset=utf-8', '.png': 'image/png', '.glb': 'model/gltf-binary', '.json': 'application/json', '.bytes': 'application/octet-stream' };
const server = http.createServer((req, res) => {
  let url = decodeURIComponent(req.url.split('?')[0]);
  let base = path.join(DIR, 'public');
  if (url.startsWith('/three/')) {
    base = path.join(DIR, 'node_modules/three/build');
    url = url.slice(6);
  }
  if (url.startsWith('/vox/')) {     // Unity 와 같은 복셀 에셋을 웹 클라이언트도 쓴다
    base = path.join(DIR, 'unity/Assets/Resources/Vox');
    url = url.slice(4);
    if (url.endsWith('.meta')) { res.writeHead(404).end(); return; }
  }
  if (url === '/') url = '/index.html';
  const file = path.normalize(path.join(base, url));
  if (!file.startsWith(base)) { res.writeHead(403).end(); return; }
  fs.readFile(file, (err, data) => {
    if (err) { res.writeHead(404).end('not found'); return; }
    res.writeHead(200, { 'Content-Type': MIME[path.extname(file)] || 'application/octet-stream', 'Cache-Control': 'no-cache' });
    res.end(data);
  });
});

const wss = new WebSocketServer({ server, maxPayload: 4096 });
wss.on('connection', (ws) => {
  const p = newPlayer(ws);
  ws.on('message', (data) => handleRaw(p, data.toString()));
  ws.on('close', () => onClose(p));
  ws.on('error', () => {});
});

server.listen(PORT, () => console.log(`누구구구 → http://localhost:${PORT}`));
