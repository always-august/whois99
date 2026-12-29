// Cloudflare 배포용 정적 파일 묶음(dist/)을 만든다: 웹 클라이언트 + 복셀 에셋 + three.js
import fs from 'fs';
import path from 'path';
import { fileURLToPath } from 'url';

const ROOT = path.join(path.dirname(fileURLToPath(import.meta.url)), '..');
const DIST = path.join(ROOT, 'dist');
fs.rmSync(DIST, { recursive: true, force: true });
fs.cpSync(path.join(ROOT, 'public'), DIST, { recursive: true });
fs.mkdirSync(path.join(DIST, 'vox'));
const VOX = path.join(ROOT, 'unity/Assets/Resources/Vox');
for (const f of fs.readdirSync(VOX)) if (!f.endsWith('.meta')) fs.copyFileSync(path.join(VOX, f), path.join(DIST, 'vox', f));
fs.mkdirSync(path.join(DIST, 'three'));
fs.copyFileSync(path.join(ROOT, 'node_modules/three/build/three.module.js'), path.join(DIST, 'three/three.module.js'));
console.log('dist 준비 완료');
