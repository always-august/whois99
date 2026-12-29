// 누구구구: Cloudflare Worker. 정적 파일은 Workers 정적 에셋(dist/)이 내보내고,
// /ws 로 들어온 WebSocket 은 Durable Object 하나(GameServer)가 받아 모든 방을 메모리에서 돌린다.
// 게임 규칙은 Node 서버와 같은 game-core.js 를 쓴다.
import { newPlayer, handleRaw, onClose } from './game-core.js';

export default {
  async fetch(req, env) {
    const url = new URL(req.url);
    if (url.pathname === '/ws') return env.GAME.get(env.GAME.idFromName('main')).fetch(req);
    return env.ASSETS.fetch(req);
  },
};

export class GameServer {
  async fetch(req) {
    if (req.headers.get('Upgrade') !== 'websocket') return new Response('WebSocket 으로 접속하세요', { status: 426 });
    const pair = new WebSocketPair();
    const client = pair[0], server = pair[1];
    server.accept();
    const p = newPlayer(server);
    let closed = false;
    const bye = () => { if (!closed) { closed = true; onClose(p); } };
    server.addEventListener('message', (e) => { if (typeof e.data === 'string') handleRaw(p, e.data); });
    server.addEventListener('close', bye);
    server.addEventListener('error', bye);
    return new Response(null, { status: 101, webSocket: client });
  }
}
