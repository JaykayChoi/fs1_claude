
-- +migrate Up

-- quest_state enum: 0=ready(start dialogue unseen), 1=in_progress.
-- Natural zero default; quests with PrevStartDialogueNo==0 are normalized to
-- in_progress in memory at load (RefreshMainQuest) — never stored as a special default.
ALTER TABLE `main_quests` ADD COLUMN `state` TINYINT NOT NULL DEFAULT '0' AFTER `count`;

-- +migrate Down

ALTER TABLE `main_quests` DROP COLUMN `state`;
