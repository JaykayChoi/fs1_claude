
-- +migrate Up

-- uwo-style hot/cold split: `auctions` holds ACTIVE listings only (bounded by
-- users × AuctionMaxListingsPerUser — a sale MOVES the row to `auction_sales` inside the
-- buy transaction, so the hot table can never grow with trade volume); `auction_sales` is
-- the cold sale archive (SOLD → DONE), touched only by per-seller point lookups.

DROP TABLE IF EXISTS `auctions`;
CREATE TABLE `auctions` (
    `id` BIGINT NOT NULL,
    `server_id` INT NOT NULL,
    `seller_user_id` INT NOT NULL,
    `bidder_user_id` INT NOT NULL DEFAULT 0,
    `product_category` TINYINT NOT NULL DEFAULT 0,
    `product_no` INT NOT NULL,
    `price` BIGINT NOT NULL,
    `count` INT NOT NULL DEFAULT 1,
    `extra` JSON NULL DEFAULT NULL,
    `create_dt` DATETIME NOT NULL DEFAULT (CURRENT_TIMESTAMP),
    `expiration_dt` DATETIME NOT NULL DEFAULT (CURRENT_TIMESTAMP),
    `updated_dt` DATETIME NOT NULL DEFAULT (CURRENT_TIMESTAMP),
    PRIMARY KEY (`id`),
    INDEX `idx_auctions_seller_user_id` (`seller_user_id`),
    INDEX `idx_auctions_server_id_expiration_dt` (`server_id`, `expiration_dt`)
);

DROP TABLE IF EXISTS `auction_sales`;
CREATE TABLE `auction_sales` (
    `id` BIGINT NOT NULL,
    `server_id` INT NOT NULL,
    `seller_user_id` INT NOT NULL,
    `buyer_user_id` INT NOT NULL,
    `state` TINYINT NOT NULL DEFAULT 1,
    `product_category` TINYINT NOT NULL DEFAULT 0,
    `product_no` INT NOT NULL,
    `price` BIGINT NOT NULL,
    `count` INT NOT NULL DEFAULT 1,
    `extra` JSON NULL DEFAULT NULL,
    `create_dt` DATETIME NOT NULL DEFAULT (CURRENT_TIMESTAMP),
    `expiration_dt` DATETIME NOT NULL DEFAULT (CURRENT_TIMESTAMP),
    `transaction_dt` DATETIME NOT NULL DEFAULT (CURRENT_TIMESTAMP),
    `updated_dt` DATETIME NOT NULL DEFAULT (CURRENT_TIMESTAMP),
    PRIMARY KEY (`id`),
    INDEX `idx_auction_sales_seller_user_id_state` (`seller_user_id`, `state`)
);

-- +migrate Down

DROP TABLE IF EXISTS `auction_sales`;
DROP TABLE IF EXISTS `auctions`;
