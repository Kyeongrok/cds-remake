-- 게임 통계 D1 표 — wrangler d1 execute cds-remake-stats --remote --file=schema.sql

-- 게임이 보낸 덩이 하나에 한 줄(다시 보내도 한 번만 들어가게).
CREATE TABLE IF NOT EXISTS batches (
  batch       TEXT PRIMARY KEY,   -- 게임이 덩이마다 만든 번호
  received_at TEXT NOT NULL,
  install     TEXT NOT NULL,      -- 설치할 때 만든 무작위 번호
  version     TEXT NOT NULL
);

-- 셈 — 무엇을 몇 번. 덩이마다 줄을 쌓지 않고 (갈래 · 열쇠 · 버전 · 설치)마다 한 줄에 더한다.
-- 대시보드가 이 표를 통째로 훑으므로, 줄이 날마다 늘면 D1 무료 읽기 한도(하루 오백만 줄)를 넘는다.
-- 예전에는 counts 표에 덩이마다 한 줄씩 쌓았다 — 그 표는 옛 자료째 남아 있고 이제 안 쓴다(옮기지 않았다).
CREATE TABLE IF NOT EXISTS tally (
  kind    TEXT NOT NULL,          -- discovery · hire · dismiss · voyage · voyage_days · voyage_turns · nav · battle · error (옛 줄: menu · city)
  key     TEXT NOT NULL,          -- 발견물 번호 · 인물 번호 · 「떠난 도시>닿은 도시」 · pick:quick / end:arrived … · sea:Won / land:win … · 「오류 갈래@클래스.메서드」
  version TEXT NOT NULL,
  install TEXT NOT NULL,
  name    TEXT NOT NULL,          -- 발견물 · 부하 이름, 항해는 「리스본 > 세비야」(그 밖은 빈 글)
  n       INTEGER NOT NULL,
  days    INTEGER NOT NULL DEFAULT 0,   -- 항해(voyage)의 날수 합 — 횟수와 한 줄에 더한다(migrate-voyage.sql). 옛 줄은 voyage_days 갈래에 있다
  turns   INTEGER NOT NULL DEFAULT 0,   -- 항해의 선회 합. 옛 줄은 voyage_turns 갈래에 있다
  PRIMARY KEY (kind, key, version, install)
) WITHOUT ROWID;

-- 같은 셈을 받은 날(UTC)마다도 — 대시보드의 하루 · 주 · 달 거르기가 센다(migrate-period.sql). 35일 지난 줄은 지운다.
CREATE TABLE IF NOT EXISTS tally_daily (
  day     TEXT NOT NULL,          -- 받은 날(UTC, yyyy-MM-dd)
  kind    TEXT NOT NULL,
  key     TEXT NOT NULL,
  version TEXT NOT NULL,
  install TEXT NOT NULL,
  name    TEXT NOT NULL,
  n       INTEGER NOT NULL,
  PRIMARY KEY (day, kind, key, version, install)
) WITHOUT ROWID;

-- 대시보드 집계를 묵혀 두는 곳 — 열쇠는 버전(전체 기간, 전체 버전은 빈 글) 또는 「기간:버전」(하루 · 주 · 달)마다 한 줄, 한 시간이 지나면 새로 센다.
CREATE TABLE IF NOT EXISTS snapshots (
  version TEXT PRIMARY KEY,
  made_at TEXT NOT NULL,
  body    TEXT NOT NULL
);

-- 설치마다 지금 켜 둔 옵션 — 한 설치에 한 줄, 보낼 때마다 마지막 값 한 벌로 덮는다.
-- 예전에는 mods 표에 옵션마다 한 줄씩 적었다 — 새 설치 하나에 백 줄 넘게 쓰여 D1 하루 쓰기 한도(십만 줄)가 찼다.
-- 그 표는 옛 자료째 남아 있고 이제 안 쓴다(migrate-options.sql 로 옮겼다).
CREATE TABLE IF NOT EXISTS options (
  install    TEXT PRIMARY KEY,
  version    TEXT NOT NULL,
  updated_at TEXT NOT NULL,
  body       TEXT NOT NULL        -- {"GameSettings 의 속성 이름": 값} — 참·거짓은 1·0, 단계 옵션은 그 값
) WITHOUT ROWID;

-- 하드코어 랭킹 — 하드코어 판이 게임 오버가 될 때 게임이 한 판에 한 줄 보낸다(같은 판은 한 번만 들어간다).
-- 순위는 발견물 수가 많은 차례, 같으면 더 이른 게임 날짜에 끝난 차례다.
CREATE TABLE IF NOT EXISTS hardcore (
  game_id     TEXT PRIMARY KEY,   -- 판 표지(Player.GameId)
  install     TEXT NOT NULL,
  version     TEXT NOT NULL,
  name        TEXT NOT NULL,      -- NEW GAME 에서 지은 주인공 이름
  nation      TEXT NOT NULL,      -- 나라 이름(포르투갈 · 에스파니아 …)
  discoveries INTEGER NOT NULL,
  died        TEXT NOT NULL,      -- 게임 오버가 된 게임 날짜(yyyy-MM-dd)
  cause       INTEGER NOT NULL,   -- 게임 오버 그림 — 11 반란 · 일기토 · 감옥 따위, 12 함대 · 해전, 13 육상전
  marks       TEXT NOT NULL,      -- 한 번이라도 켠 · 줄인 모드와 쓴 개발 기능(JSON 배열, HardcoreRules 의 열쇠). [] 이면 순수
  received_at TEXT NOT NULL
) WITHOUT ROWID;
CREATE INDEX IF NOT EXISTS hardcore_rank ON hardcore (discoveries DESC, died);

-- 날마다 · 버전마다 설치 하나에 한 줄(그날 받은 덩이 수) — 대시보드의 설치 수 · 덩이 수 · 날짜별 표 · 버전 목록을 batches 대신 여기서 센다.
-- batches 는 덩이마다 한 줄이라 날마다 늘고, 집계가 그것을 세 번 훑어 D1 하루 읽기 한도(오백만 줄)의 큰 몫을 먹었다.
CREATE TABLE IF NOT EXISTS daily (
  day     TEXT NOT NULL,          -- 받은 날(UTC, yyyy-MM-dd)
  version TEXT NOT NULL,
  install TEXT NOT NULL,
  batches INTEGER NOT NULL,
  PRIMARY KEY (day, version, install)
) WITHOUT ROWID;

-- 누적 집계 — 하루 · 주 · 달 · 전체마다, 버전마다와 모든 버전('')에 설치 수 · 덩이 수(migrate-rollup.sql). 받을 때 더한다.
-- 대시보드는 daily 를 훑지 않고 이것을 읽는다 — daily 를 통째로 훑던 날짜별 탭이 D1 하루 읽기 한도를 넘겼다(2026-11-24).
CREATE TABLE IF NOT EXISTS rollup (
  grain    TEXT NOT NULL,          -- day · week · month · all
  key      TEXT NOT NULL,          -- yyyy-MM-dd · 그 주 월요일 yyyy-MM-dd · yyyy-MM · ''(all)
  version  TEXT NOT NULL,          -- 게임 버전, ''는 모든 버전
  installs INTEGER NOT NULL,
  batches  INTEGER NOT NULL,
  play     INTEGER NOT NULL DEFAULT 0,   -- 플레이 시간 합(초, play 갈래의 n) — /v1/playtime 이 읽는다(migrate-playtime.sql)
  PRIMARY KEY (grain, key, version)
) WITHOUT ROWID;

-- 그 칸에서 이미 센 설치 — 처음 보는 설치일 때만 rollup.installs 를 더한다. 지난 날 · 주 · 달의 줄은 Worker 가 지운다.
CREATE TABLE IF NOT EXISTS rollup_seen (
  grain   TEXT NOT NULL,
  key     TEXT NOT NULL,
  version TEXT NOT NULL,
  install TEXT NOT NULL,
  PRIMARY KEY (grain, key, version, install)
) WITHOUT ROWID;

-- 옛 판이 voyage_days · voyage_turns 갈래로 따로 적은 항해 날수 · 선회 — 버전마다 한 줄로 묶어 둔다(migrate-reads.sql).
-- 집계는 tally 의 그 줄들을 안 읽고 이것을 읽는다. 새 항해는 voyage 줄의 days · turns 칸에 더해지므로 이 표는 더 늘지 않는다.
CREATE TABLE IF NOT EXISTS voyage_legacy (
  version TEXT PRIMARY KEY,
  body    TEXT NOT NULL           -- {"떠난 도시>닿은 도시": [날수 합, 선회 합]}
) WITHOUT ROWID;

-- 주인공 — 판마다 한 줄, 처음 받은 값과 마지막 값(migrate-heroes.sql).
CREATE TABLE IF NOT EXISTS heroes (
  game_id         TEXT PRIMARY KEY,   -- 판 표지(Player.GameId)
  install         TEXT NOT NULL,
  version         TEXT NOT NULL,      -- 마지막으로 보낸 판의 버전
  first_at        TEXT NOT NULL,      -- 처음 받은 때
  updated_at      TEXT NOT NULL,      -- 마지막으로 받은 때
  name            TEXT NOT NULL,      -- 주인공 이름
  nation          TEXT NOT NULL,      -- 나라 이름
  first_date      TEXT NOT NULL,      -- 처음 받았을 때의 게임 날짜(yyyy-MM-dd)
  date            TEXT NOT NULL,      -- 마지막으로 받았을 때의 게임 날짜
  first_abilities TEXT NOT NULL,      -- 처음 받은 능력치 여섯(JSON — 체력 · 지력 · 무력 · 매력 · 운 · 신앙심, 보이는 값)
  abilities       TEXT NOT NULL,      -- 마지막으로 받은 능력치 여섯
  first_flagship  TEXT NOT NULL DEFAULT '',   -- 처음 받은 기함 선체 이름(v1.1.57 부터, migrate-invest.sql)
  flagship        TEXT NOT NULL DEFAULT '',   -- 마지막으로 받은 기함 선체 이름
  invested        INTEGER NOT NULL DEFAULT 0, -- 교역소 투자 합(닢)
  investments     TEXT NOT NULL DEFAULT '{}'  -- {도시 이름: 누적 금액}(JSON, 많이 넣은 30곳)
) WITHOUT ROWID;
CREATE INDEX IF NOT EXISTS heroes_recent ON heroes (updated_at DESC);

-- 버그 리포트 — 게임의 「버그 리포트」 창이 보낸 글.
CREATE TABLE IF NOT EXISTS bug_reports (
  id         INTEGER PRIMARY KEY AUTOINCREMENT,
  created_at TEXT NOT NULL,               -- 받은 때(ISO, UTC)
  version    TEXT NOT NULL,               -- 게임 버전
  install    TEXT NOT NULL,               -- 설치할 때 만든 무작위 번호(게임 통계와 같은 것)
  text       TEXT NOT NULL,               -- 사용자가 쓴 글(8000자까지)
  context    TEXT NOT NULL,               -- 게임이 붙인 것(JSON: 버전 · OS · 화면 · 지금 자리 · 모드 · 오류 기록 끝)
  status     TEXT NOT NULL DEFAULT 'new', -- new · seen · fixed · wontfix
  note       TEXT,                        -- 고친 사람의 메모(관리자끼리만)
  reply      TEXT                         -- 보낸 사람에게 보이는 답(게임의 「내 리포트」, migrate-reply.sql)
);

CREATE INDEX IF NOT EXISTS bug_reports_status ON bug_reports (status, id);
-- 한 시간에 받는 수를 셀 때 표를 다 훑지 않게 한다.
CREATE INDEX IF NOT EXISTS bug_reports_created ON bug_reports (created_at, install);
-- 설치 하나가 보낸 리포트(「내 리포트」)를 고를 때.
CREATE INDEX IF NOT EXISTS bug_reports_install ON bug_reports (install, id);

-- 파일 자체는 KV(SHARES)에 있다: file:<uuid> = .cdsdiscovery, pic:<uuid> = 미리보기 PNG.
CREATE TABLE IF NOT EXISTS shared_discoveries (
  uuid        TEXT PRIMARY KEY,   -- 발견물 UUID(게임의 UserDiscoveries.Entry.Uuid) — 다시 올리면 같은 줄을 고친다
  name        TEXT NOT NULL,
  category    INTEGER NOT NULL,
  author      TEXT NOT NULL,
  license     TEXT NOT NULL,
  description TEXT NOT NULL,      -- 설명 앞 300자
  size        INTEGER NOT NULL,   -- 파일 바이트
  has_movie   INTEGER NOT NULL,
  has_picture INTEGER NOT NULL,
  version     TEXT NOT NULL,      -- 올린 게임 버전
  owner       TEXT NOT NULL,      -- 올린 설치(install) — 고치기 · 지우기는 이 설치만. 목록에는 안 낸다
  created_at  TEXT NOT NULL,
  updated_at  TEXT NOT NULL,
  rev         INTEGER NOT NULL DEFAULT 1,
  downloads   INTEGER NOT NULL DEFAULT 0,
  reports     INTEGER NOT NULL DEFAULT 0,
  hidden      INTEGER NOT NULL DEFAULT 0,  -- 관리자가 숨겼거나 신고가 쌓여 숨은 것
  wants_official INTEGER NOT NULL DEFAULT 0,  -- 올린 분이 정식 버전에 넣어도 좋다고 했는지(올리기 창 체크박스)
  likes       INTEGER NOT NULL DEFAULT 0,     -- 좋아요 수(share_likes 줄 수)
  kind        TEXT NOT NULL DEFAULT 'discovery'  -- 'discovery' 커스텀 발견물 · 'quest' 추가 퀘스트
);

-- 좋아요 — 설치마다 한 번. 누른 줄을 지우면 취소다.
CREATE TABLE IF NOT EXISTS share_likes (
  uuid       TEXT NOT NULL,
  install    TEXT NOT NULL,
  created_at TEXT NOT NULL,
  PRIMARY KEY (uuid, install)
);
CREATE INDEX IF NOT EXISTS shared_discoveries_updated ON shared_discoveries (updated_at);

-- 신고 — 설치마다 한 번만 센다.
CREATE TABLE IF NOT EXISTS share_reports (
  uuid       TEXT NOT NULL,
  install    TEXT NOT NULL,
  reason     TEXT NOT NULL,
  created_at TEXT NOT NULL,
  PRIMARY KEY (uuid, install)
);

-- 판 이력 — 올릴 때마다 한 줄(판 번호 · 고친 내용). 파일은 마지막 판만 KV 에 둔다.
CREATE TABLE IF NOT EXISTS share_revisions (
  uuid       TEXT NOT NULL,
  rev        INTEGER NOT NULL,
  note       TEXT NOT NULL,        -- 올린 분이 적은 고친 내용(200자)
  size       INTEGER NOT NULL,
  created_at TEXT NOT NULL,
  PRIMARY KEY (uuid, rev)
);
