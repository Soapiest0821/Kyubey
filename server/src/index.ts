import { DurableObject } from "cloudflare:workers";

/**
 * 한 사람의 기기들(묶음, room) 사이에서 기록을 전해 준다. 내용은 기기에서 암호화해 와서 여기서는 못 읽는다.
 * 하는 일은 받은 차례대로 번호를 매겨 쌓고, 달라는 데부터 돌려주고, 새것이 왔다고 알려 주는 것뿐이다.
 *
 *   PUT    /rooms/{id}                    묶음 만들기 (이미 내 것이면 그대로 둔다)
 *   POST   /rooms/{id}/batches            변경 한 뭉치 올리기 → { seq }
 *   GET    /rooms/{id}/batches?after=n    n 뒤의 뭉치들 → { items: [{ seq, data }], more }
 *   GET    /rooms/{id}/live               웹소켓. 새 뭉치가 오면 그 번호를 보낸다
 *   DELETE /rooms/{id}                    묶음째 지우기
 *   PUT    /pairings/{id}                 새 기기에 넘길 것 잠깐 맡기기
 *   POST   /pairings/{id}/claim           한 번만 찾아가기
 *
 * 묶음은 다 Authorization: Bearer {토큰} 이 있어야 한다. 토큰은 묶음 열쇠에서 나온 것이고 서버에는 해시만 남긴다.
 */

interface Bindings {
  ROOM: DurableObjectNamespace<Room>;
  PAIRING: DurableObjectNamespace<Pairing>;
  NEW_LIMIT: RateLimit;
  ALL_LIMIT: RateLimit;
}

const MAX_BATCH = 1024 * 1024;
const MAX_ROOM = 200 * 1024 * 1024;
const MAX_PAGE_ITEMS = 100;
const MAX_PAGE_BYTES = 2 * 1024 * 1024;
const MAX_PAIRING = 8 * 1024;
const PAIRING_MS = 5 * 60 * 1000;

const fail = (status: number, error: string) => Response.json({ error }, { status });

export default {
  async fetch(request: Request, env: Bindings): Promise<Response> {
    const path = /^\/(rooms|pairings)\/([0-9a-f]{32})(?:\/(batches|live|claim))?$/.exec(new URL(request.url).pathname);
    if (!path) return fail(404, "not found");
    const who = visitor(request);
    if (!(await env.ALL_LIMIT.limit({ key: who })).success) return fail(429, "slow down");
    // 묶음은 아무나 만들 수 있어서, 하나가 마구 만들어 자리를 다 쓰지 못하게 더 빡빡하게 센다
    if (request.method === "PUT" && !(await env.NEW_LIMIT.limit({ key: who })).success) return fail(429, "slow down");
    const names = path[1] === "rooms" ? env.ROOM : env.PAIRING;
    return names.get(names.idFromName(path[2]) as never).fetch(request);
  },
} satisfies ExportedHandler<Bindings>;

/** 요청 수를 셀 때 쓰는 이름. IPv6 는 한 집이 앞 네 마디를 통째로 받으니 거기까지만 본다 */
function visitor(request: Request): string {
  const ip = request.headers.get("cf-connecting-ip") ?? "";
  if (!ip.includes(":")) return ip;
  const [head, tail] = ip.split("::");
  const groups = head ? head.split(":") : [];
  // "::" 는 0 이 이어진 자리를 줄인 것 — 앞 네 마디에 걸치면 채워서 센다
  if (tail !== undefined) while (groups.length < 4) groups.push("0");
  return groups.slice(0, 4).join(":");
}

/** 너무 크면 null. 길이를 안 밝히고 보내도 다 받아 두기 전에 끊는다 */
async function read(request: Request, max: number): Promise<Uint8Array | null> {
  if (Number(request.headers.get("content-length") ?? 0) > max) return null;
  const parts: Uint8Array[] = [];
  let size = 0;
  for await (const part of request.body ?? []) {
    size += part.byteLength;
    if (size > max) return null;
    parts.push(part);
  }
  const all = new Uint8Array(size);
  let at = 0;
  for (const part of parts) {
    all.set(part, at);
    at += part.byteLength;
  }
  return all;
}

async function tokenHash(request: Request): Promise<string | null> {
  const token = /^Bearer ([0-9a-f]{64})$/.exec(request.headers.get("authorization") ?? "")?.[1];
  if (!token) return null;
  const hash = await crypto.subtle.digest("SHA-256", new TextEncoder().encode(token));
  return new Uint8Array(hash).toHex();
}

export class Room extends DurableObject<Bindings> {
  private get sql() {
    return this.ctx.storage.sql;
  }

  /** 묶음을 만든 토큰의 해시. 아직 없는 묶음이면 null — 없는 번호를 찔러 봐도 아무것도 안 남게 표도 만들 때 만든다 */
  private owner(): string | null {
    if (this.sql.exec("SELECT 1 FROM sqlite_master WHERE name = 'room'").toArray().length === 0) return null;
    return this.sql.exec<{ auth: string }>("SELECT auth FROM room").one().auth;
  }

  async fetch(request: Request): Promise<Response> {
    const url = new URL(request.url);
    const what = `${request.method} ${url.pathname.split("/")[3] ?? ""}`;
    const auth = await tokenHash(request);
    if (!auth) return fail(401, "no token");
    const owner = this.owner();

    if (what === "PUT ") {
      if (owner === null) {
        this.ctx.storage.transactionSync(() => {
          this.sql.exec("CREATE TABLE room (auth TEXT NOT NULL, bytes INTEGER NOT NULL)");
          this.sql.exec("CREATE TABLE batches (seq INTEGER PRIMARY KEY AUTOINCREMENT, data BLOB NOT NULL)");
          this.sql.exec("INSERT INTO room VALUES (?, 0)", auth);
        });
        return Response.json({}, { status: 201 });
      }
      return owner === auth ? Response.json({}) : fail(403, "wrong token");
    }
    // 없는 묶음과 남의 묶음은 가려 준다 — 지운 묶음에 남은 기기가 연결이 끊긴 걸 알아야 한다
    if (owner === null) return fail(404, "no room");
    if (owner !== auth) return fail(403, "wrong token");

    switch (what) {
      case "POST batches":
        return this.push(request);
      case "GET batches":
        return this.pull(Number(url.searchParams.get("after") ?? 0));
      case "GET live":
        return this.live(request);
      case "DELETE ":
        for (const socket of this.ctx.getWebSockets()) socket.close(4404, "gone");
        await this.ctx.storage.deleteAll();
        return Response.json({});
      default:
        return fail(405, "bad method");
    }
  }

  private async push(request: Request): Promise<Response> {
    const data = await read(request, MAX_BATCH);
    if (!data) return fail(413, "too big");
    if (data.byteLength === 0) return fail(400, "empty");
    // 본문을 받는 사이 묶음이 지워졌을 수 있다
    if (this.owner() === null) return fail(404, "no room");
    const { bytes } = this.sql.exec<{ bytes: number }>("SELECT bytes FROM room").one();
    if (bytes + data.byteLength > MAX_ROOM) return fail(507, "room full");
    const seq = this.ctx.storage.transactionSync(() => {
      this.sql.exec("UPDATE room SET bytes = bytes + ?", data.byteLength);
      return this.sql.exec<{ seq: number }>("INSERT INTO batches (data) VALUES (?) RETURNING seq", data.buffer as ArrayBuffer).one().seq;
    });
    for (const socket of this.ctx.getWebSockets()) {
      try {
        socket.send(String(seq));
      } catch {
        // 막 끊긴 기기 — 다시 붙으면 알아서 가져간다
      }
    }
    return Response.json({ seq });
  }

  private pull(after: number): Response {
    if (!Number.isSafeInteger(after) || after < 0) return fail(400, "bad after");
    const items: { seq: number; data: string }[] = [];
    let size = 0;
    let more = false;
    for (const row of this.sql.exec<{ seq: number; data: ArrayBuffer }>("SELECT seq, data FROM batches WHERE seq > ? ORDER BY seq LIMIT ?", after, MAX_PAGE_ITEMS + 1)) {
      if (items.length === MAX_PAGE_ITEMS || (items.length > 0 && size + row.data.byteLength > MAX_PAGE_BYTES)) {
        more = true;
        break;
      }
      size += row.data.byteLength;
      items.push({ seq: row.seq, data: new Uint8Array(row.data).toBase64() });
    }
    return Response.json({ items, more });
  }

  private live(request: Request): Response {
    if (request.headers.get("upgrade")?.toLowerCase() !== "websocket") return fail(426, "websocket only");
    const pair = new WebSocketPair();
    this.ctx.acceptWebSocket(pair[1]);
    return new Response(null, { status: 101, webSocket: pair[0] });
  }

  webSocketMessage(): void {}

  webSocketClose(socket: WebSocket, code: number): void {
    // 1005 · 1006 은 그대로 되돌려 보낼 수 없는 번호다
    socket.close(code === 1005 || code === 1006 ? 1000 : code);
  }
}

/** 새 기기에 묶음 열쇠를 넘기는 자리. 안에 든 건 QR 에만 있는 열쇠로 잠겨 있고, 한 번 찾아가거나 5분이 지나면 없어진다 */
export class Pairing extends DurableObject<Bindings> {
  async fetch(request: Request): Promise<Response> {
    const what = `${request.method} ${new URL(request.url).pathname.split("/")[3] ?? ""}`;
    if (what === "PUT ") {
      const data = await read(request, MAX_PAIRING);
      if (!data) return fail(413, "too big");
      if (data.byteLength === 0) return fail(400, "empty");
      if (this.ctx.storage.kv.get("data") !== undefined) return fail(409, "taken");
      this.ctx.storage.kv.put("data", data);
      this.ctx.storage.kv.put("until", Date.now() + PAIRING_MS);
      await this.ctx.storage.setAlarm(Date.now() + PAIRING_MS);
      return Response.json({ seconds: PAIRING_MS / 1000 }, { status: 201 });
    }
    if (what === "POST claim") {
      const data = this.ctx.storage.kv.get<Uint8Array>("data");
      const until = this.ctx.storage.kv.get<number>("until") ?? 0;
      if (data === undefined || Date.now() > until) return fail(404, "gone");
      // 여기까지 기다림(await)이 없어서 둘이 동시에 와도 하나만 가져간다
      this.ctx.storage.kv.delete("data");
      await this.ctx.storage.deleteAll();
      return new Response(data as Uint8Array<ArrayBuffer>);
    }
    return fail(405, "bad method");
  }

  async alarm(): Promise<void> {
    await this.ctx.storage.deleteAll();
  }
}
