# 누구구구

진짜 비둘기 틈에 숨은 사람 비둘기를 경비가 찾아내는 멀티플레이 게임입니다. 최대 10명.

- 비둘기: 제한시간(1, 3, 5분)을 버티면 이깁니다. 배가 비면 몸이 길어져 들키기 쉬우니 식빵을 쪼아 먹어야 합니다.
- 경비: 제한시간 안에 사람 비둘기를 전부 잡아야 이깁니다. 총알은 경비 한 명당 플레이어 비둘기 수의 3배이고, 플레이어 비둘기는 두 발을 맞혀야 잡힙니다.

## 웹판 실행

Node.js 18 이상이 필요합니다.

```bash
npm install
npm start
```

브라우저에서 http://localhost:3000 을 열고 방을 만든 뒤, 입장번호나 초대 링크를 친구에게 보냅니다.
포트는 `PORT` 환경변수로 바꿀 수 있습니다.

조작: WASD 이동, 마우스 시점, Shift 빨리 걷기/달리기, E 쪼기, Space 푸드덕, Q 구구, 클릭 사격, V 경비 1인칭 전환.

## Cloudflare 에 올리기

서버는 Cloudflare Workers 에서도 돌아갑니다. 방 상태는 Durable Object 하나가 메모리에 들고 있습니다.

```bash
npx wrangler login
```

```bash
npm run cf:deploy
```

배포가 끝나면 나오는 `https://whois99.<계정>.workers.dev` 주소를 친구에게 보내면 됩니다.
로컬에서 Workers 환경으로 돌려 보려면 `npm run cf:dev` 를 씁니다.

## 폴더

- `game-core.js`: 게임 규칙과 방 관리 (Node, Workers 공용)
- `server.js`: Node 서버 (정적 파일 + WebSocket)
- `worker.js`, `wrangler.toml`: Cloudflare Workers 서버
- `public/`: 웹 클라이언트 (three.js)
- `unity/`: Unity 6 클라이언트 (맥, iOS)
- `blender/`: 복셀 에셋 생성 스크립트 (Blender 4.5)
