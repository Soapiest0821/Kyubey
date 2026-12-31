# 동기화 서버

PC 와 폰 사이에서 기록을 전해 주는 Cloudflare Worker. 내용은 기기에서 암호화해 와서 서버는 못 읽는다.
무엇을 하는지는 [`src/index.ts`](src/index.ts) 맨 위에, 기기 쪽 코드는 [`../src/Kyubey.Core/Sync`](../src/Kyubey.Core/Sync) 에 있다.

```
npm install
npm run check   # 타입 검사
npm run dev     # 이 PC 에서만 열리는 시험 서버 (http://127.0.0.1:8787). 계정이 없어도 된다
```

서버를 켜 둔 채 기기 쪽까지 시험하려면:

```
set KYUBEY_SYNC_SERVER=http://127.0.0.1:8787
Kyubey.exe --selftest <보고서>   # "sync: ok (서버까지)" 가 나와야 한다
```
