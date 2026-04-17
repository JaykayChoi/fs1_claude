# MySQL Schema

> 이 파일은 `go/mig/migrations/` 마이그레이션 파일들의 최종 결과 스키마입니다.
> 마지막 반영 마이그레이션: `20260417153927-create_facilities_table.sql`

## accounts

계정 정보. 로그인 인증(dev/apple/google/email) 및 밴 상태 관리.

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

유저 정보. 하나의 계정이 여러 서버에 유저를 가질 수 있음.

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

서버 목록. 클러스터별 서버 관리.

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

## vaults

재화/스택형 아이템 보관함. 유저별 단순 수량 아이템(골드, 젬 등) 저장.

```sql
CREATE TABLE `vaults` (
  `user_id` INT NOT NULL,
  `item_id` BIGINT NOT NULL DEFAULT '0',
  `item_no` INT NOT NULL,
  `amount` BIGINT NOT NULL DEFAULT '0',
  `updated_dt` DATETIME NOT NULL DEFAULT (CURRENT_TIMESTAMP),
  PRIMARY KEY (`user_id`, `item_id`),
  INDEX `idx_vaults_item_no` (`item_no`)
);
```

## items

장비/고유 아이템. 유저별 개별 아이템(레벨, 옵션 JSON 포함) 저장.

```sql
CREATE TABLE `items` (
  `user_id` INT NOT NULL,
  `item_id` BIGINT NOT NULL DEFAULT '0',
  `item_no` INT NOT NULL,
  `amount` BIGINT NOT NULL DEFAULT '0',
  `lv` INT NOT NULL DEFAULT '0',
  `opt` JSON NOT NULL,
  `updated_dt` DATETIME NOT NULL DEFAULT (CURRENT_TIMESTAMP),
  PRIMARY KEY (`user_id`, `item_id`),
  INDEX `idx_items_item_no` (`item_no`)
);
```

## nicknames

유저 닉네임 및 채팅 프로필. 유저당 하나.

```sql
CREATE TABLE `nicknames` (
  `user_id` INT UNSIGNED NOT NULL,
  `nickname` VARCHAR(24) NOT NULL COLLATE 'utf8mb4_unicode_ci',
  `nickname_change_count` INT NOT NULL DEFAULT '0',
  `chat_profile_image_no` INT NOT NULL DEFAULT '0',
  `created_dt` DATETIME(3) NOT NULL DEFAULT (CURRENT_TIMESTAMP(3)),
  `updated_dt` DATETIME NULL DEFAULT NULL,
  PRIMARY KEY (`user_id`),
  UNIQUE KEY `nickname` (`nickname`)
);
```

## apple_accounts

Apple 로그인 매핑. Apple ID와 계정 연결.

```sql
CREATE TABLE `apple_accounts` (
  `apple_id` VARCHAR(255) NOT NULL COLLATE 'utf8mb4_unicode_ci',
  `account_id` INT NOT NULL,
  `updated_dt` DATETIME NOT NULL DEFAULT (CURRENT_TIMESTAMP),
  PRIMARY KEY (`apple_id`)
);
```

## google_accounts

Google 로그인 매핑. Google ID와 계정 연결.

```sql
CREATE TABLE `google_accounts` (
  `google_id` VARCHAR(255) NOT NULL COLLATE 'utf8mb4_unicode_ci',
  `account_id` INT NOT NULL,
  `updated_dt` DATETIME NOT NULL DEFAULT (CURRENT_TIMESTAMP),
  PRIMARY KEY (`google_id`)
);
```

## guests

게스트 로그인 매핑. 디바이스 ID와 계정 연결.

```sql
CREATE TABLE `guests` (
  `device_id` BINARY(16) NOT NULL,
  `account_id` INT NOT NULL,
  PRIMARY KEY (`device_id`)
);
```

## facilities

섬에 배치된 시설물. 유저별 시설 상태, 생산 정보, 위치, 옵션 저장.

```sql
CREATE TABLE `facilities` (
  `user_id` INT NOT NULL,
  `facility_id` BIGINT NOT NULL DEFAULT '0',
  `facility_no` INT NOT NULL,
  `state` TINYINT NOT NULL DEFAULT '0',
  `producingItemNo` INT NOT NULL DEFAULT '0',
  `producingItemAmount` INT NOT NULL DEFAULT '0',
  `pos_x` INT NOT NULL DEFAULT '0',
  `pos_y` INT NOT NULL DEFAULT '0',
  `end_dt` DATETIME DEFAULT NULL,
  `opt` JSON NOT NULL,
  `updated_dt` DATETIME NOT NULL DEFAULT (CURRENT_TIMESTAMP),
  `created_dt` DATETIME NOT NULL DEFAULT (CURRENT_TIMESTAMP),
  PRIMARY KEY (`user_id`, `facility_id`),
  INDEX `idx_facilities_facility_no` (`facility_no`)
);
```

## 관계

- `users.account_id` → `accounts.account_id` (1:N, 한 계정 여러 서버 유저)
- `users.server_id` → `servers.server_id` (N:1, 유저가 속한 서버)
- `vaults.user_id` → `users.user_id` (N:1, vault 행은 유저에 속함)
- `items.user_id` → `users.user_id` (N:1, item 행은 유저에 속함)
- `nicknames.user_id` → `users.user_id` (1:1, 유저당 닉네임 하나)
- `apple_accounts.account_id` → `accounts.account_id` (N:1, apple 로그인→계정)
- `google_accounts.account_id` → `accounts.account_id` (N:1, google 로그인→계정)
- `guests.account_id` → `accounts.account_id` (N:1, 게스트 디바이스→계정)
- `facilities.user_id` → `users.user_id` (N:1, 시설 행은 유저에 속함)
