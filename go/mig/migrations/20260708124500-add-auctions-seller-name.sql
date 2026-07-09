-- +migrate Up
-- Seller nickname denormalized at register time: the browse surface is Redis-served, so a
-- query-time nicknames join is unavailable there. A later nickname change does NOT update
-- existing listings. auction_sales intentionally has NO such column (archive rows are always
-- the viewer's own sales); the buy-time row move stays column-explicit.
ALTER TABLE `auctions`
    ADD COLUMN `seller_name` VARCHAR(24) NOT NULL DEFAULT '' AFTER `seller_user_id`;

-- +migrate Down
ALTER TABLE `auctions`
    DROP COLUMN `seller_name`;
