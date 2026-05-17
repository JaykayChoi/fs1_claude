
-- +migrate Up

-- Phase B (server scalability spec, AC #6 / plan B1):
-- 사용자가 현재 어느 lobbyd / pushd 노드에 있는지를 추적하는 컬럼.
-- 용도는 두 가지:
--   1. GM kick: 운영 툴이 user_id → lobbyd nodeId → addr (Redis 조회) → kick API 호출
--   2. Cross-lobbyd dup-login 감지: 다른 lobbyd 에 로그인하는 사용자의 prev_node_id
--      를 CAS UPDATE 로 atomic 하게 read+write (Phase F CompareAndSwapUserLastLobbydId).
-- Login 시 SET, logout/expire 시 NULL/0 으로 reset.
-- realmd 가 evict 된 노드의 stale entry 를 cleanup (WHERE last_lobbyd_id = N).

ALTER TABLE `users`
	ADD COLUMN `last_lobbyd_id` INT NOT NULL DEFAULT '0' AFTER `last_logout_dt`,
	ADD COLUMN `last_pushd_id` INT NOT NULL DEFAULT '0' AFTER `last_lobbyd_id`;

-- realmd 의 cleanup 쿼리 `UPDATE users SET last_lobbyd_id = 0 WHERE last_lobbyd_id = N`
-- 가 자주 호출됨. cardinality 가 degenerate (대부분 0) 하지만 N>0 인 row 만 찾는
-- WHERE 절은 B-tree seek 으로 효율적. 큰 users 테이블에서 풀스캔 회피용.
CREATE INDEX `idx_users_last_lobbyd_id` ON `users` (`last_lobbyd_id`);
CREATE INDEX `idx_users_last_pushd_id` ON `users` (`last_pushd_id`);


-- +migrate Down

ALTER TABLE `users`
	DROP INDEX `idx_users_last_lobbyd_id`,
	DROP INDEX `idx_users_last_pushd_id`,
	DROP COLUMN `last_lobbyd_id`,
	DROP COLUMN `last_pushd_id`;
