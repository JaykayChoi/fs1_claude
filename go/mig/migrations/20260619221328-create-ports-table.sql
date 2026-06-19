
-- +migrate Up

DROP TABLE IF EXISTS `ports`;
CREATE TABLE `ports` (
    `user_id` INT NOT NULL,
    `port_no` INT NOT NULL,
    `inn_updated_dt` DATETIME NOT NULL DEFAULT (CURRENT_TIMESTAMP),
    `inn_crew_no_1` INT NOT NULL DEFAULT '0',
    `inn_crew_no_2` INT NOT NULL DEFAULT '0',
    `inn_crew_no_3` INT NOT NULL DEFAULT '0',
    `updated_dt` DATETIME NOT NULL DEFAULT (CURRENT_TIMESTAMP),
    PRIMARY KEY (`user_id`, `port_no`)
);

DROP TABLE IF EXISTS `crew_unhired_records`;
CREATE TABLE `crew_unhired_records` (
    `user_id` INT NOT NULL,
    `crew_no` INT NOT NULL,
    `intimacy` TINYINT NOT NULL DEFAULT '0',
    `updated_dt` DATETIME NOT NULL DEFAULT (CURRENT_TIMESTAMP),
    PRIMARY KEY (`user_id`, `crew_no`)
);


-- +migrate Down

DROP TABLE IF EXISTS `ports`;
DROP TABLE IF EXISTS `crew_unhired_records`;
