-- 공유 갈래(커스텀 발견물 · 추가 퀘스트) — wrangler d1 execute cds-remake-stats --remote --file=migrate-share-kind.sql
-- 워커를 올리기 전에 먼저 돌린다(목록 · 올리기가 kind 칸을 읽는다). 있던 줄은 모두 발견물이다.
ALTER TABLE shared_discoveries ADD COLUMN kind TEXT NOT NULL DEFAULT 'discovery';
