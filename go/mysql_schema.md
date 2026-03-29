# MySQL Schema

> This file represents the final schema result from `go/mig/migrations/` migration files.
> Last applied migration: `20260327204248-accounts.sql`

## accounts

Account information. Manages login authentication (dev/apple/google/email) and ban status.

```sql
CREATE TABLE `accounts` (
  `account_id` INT NOT NULL,
  `account_type` INT NOT NULL DEFAULT '0',
  `ban_status` INT NOT NULL DEFAULT '0',
  `ban_reason` VARCHAR(80) NULL DEFAULT NULL,
  `ban_start_dt` DATETIME NULL DEFAULT NULL,
  `ban_end_dt` DATETIME NULL DEFAULT NULL,
  `dev_account` VARCHAR(48) NULL DEFAULT NULL,
  `dev_password` VARCHAR(60) NULL DEFAULT NULL,
  `apple_id` VARCHAR(80) NULL DEFAULT NULL,
  `google_id` VARCHAR(80) NULL DEFAULT NULL,
  `email` VARCHAR(80) NULL DEFAULT NULL,
  `created_device_id` BINARY(16) NOT NULL,
  `last_login_server_id` INT NOT NULL DEFAULT '0',
  `created_dt` DATETIME(3) NOT NULL DEFAULT (CURRENT_TIMESTAMP(3)),
  `created_platform` VARCHAR(16) NOT NULL DEFAULT 'NA',
  `last_login_dt` DATETIME NULL DEFAULT NULL,
  `last_login_device_id` BINARY(16) NULL DEFAULT NULL,
  `last_login_platform` VARCHAR(16) NOT NULL DEFAULT 'NA',
  `last_logout_dt` DATETIME NULL DEFAULT NULL,
  `acc_play_time_sec` INT NOT NULL DEFAULT '0',
  `deleted_dt` DATETIME NULL DEFAULT NULL,
  PRIMARY KEY (`account_id`),
  UNIQUE KEY `dev_account` (`dev_account`)
);
```

## users

User information. A single account can have multiple users across different servers.

```sql
CREATE TABLE `users` (
  `user_id` INT NOT NULL AUTO_INCREMENT,
  `account_id` INT NOT NULL,
  `server_id` INT NOT NULL,
  `server_flag` TINYINT NOT NULL DEFAULT '0',
  `ban_status` INT NOT NULL DEFAULT '0',
  `last_login_dt` DATETIME NOT NULL DEFAULT (CURRENT_TIMESTAMP),
  `last_logout_dt` DATETIME NULL DEFAULT NULL,
  `updated_dt` DATETIME NOT NULL DEFAULT (CURRENT_TIMESTAMP),
  PRIMARY KEY (`user_id`),
  UNIQUE INDEX `idx_users_account_id_server_id` (`account_id`, `server_id`)
);
```

## servers

Server list. Per-cluster server management.

```sql
CREATE TABLE `servers` (
  `server_id` INT NOT NULL,
  `cluster_id` INT NOT NULL,
  `population` INT NOT NULL DEFAULT '0',
  `created_dt` DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP(),
  `updated_dt` DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP(),
  PRIMARY KEY (`server_id`)
);
```

## Relationships

- `users.account_id` → `accounts.account_id` (1:N, one account can have multiple server users)
- `users.server_id` → `servers.server_id` (N:1, server the user belongs to)
