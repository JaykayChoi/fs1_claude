
-- +migrate Up

-- Guild notice (공지). Master/vice edit it via /guild/setNotice; empty string = no notice.
-- VARCHAR(200) matches the wguild.GuildNoticeMaxLength (200-rune) validation cap and mirrors
-- guestbooks.text / mails.body length. NOT NULL DEFAULT '' so every existing guild reads a clear
-- notice without a backfill.
ALTER TABLE `guilds`
    ADD COLUMN `notice` VARCHAR(200) NOT NULL DEFAULT '' AFTER `emblem_no`;

-- +migrate Down

ALTER TABLE `guilds`
    DROP COLUMN `notice`;
