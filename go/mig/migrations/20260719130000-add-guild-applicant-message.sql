
-- +migrate Up

-- Guild application message (B2). The one-line message an applicant attaches at /guild/join under
-- the Approval policy (empty for auto-join / legacy rows); managers see it in the 가입 신청 list via
-- /guild/applicants. VARCHAR(200) matches guestbooks.text / mails.body. NOT NULL DEFAULT '' so every
-- existing applicant row reads a clear message without a backfill.
ALTER TABLE `guild_applicants`
    ADD COLUMN `message` VARCHAR(200) NOT NULL DEFAULT '' AFTER `server_id`;

-- +migrate Down

ALTER TABLE `guild_applicants`
    DROP COLUMN `message`;
