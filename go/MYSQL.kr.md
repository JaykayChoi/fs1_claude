<!-- Claude: 현재 MEMORY.md/go.md/client.md에 연결되지 않은 문서. 차후 필요 시 go.md에 연결할 것. -->

# MySQL 설정

## Apple Silicon Mac

homebrew를 사용하여 mysql과 phpmyadmin을 설치하는 방법을 설명합니다.

phpmyadmin은 mysql 데이터베이스를 관리하기 위한 권장 도구입니다.

### homebrew

[Mac 패키지 관리자](https://brew.sh)

### MySQL

설치

    brew install mysql

서비스 시작

    brew services start mysql

`root` 비밀번호를 `sq123$`로 설정

    mysql_secure_installation

### php

Mac에는 내장 php가 있지만, 관리를 위해 별도로 설치

    brew install php

설치 후 가이드를 볼 수 있으며, 다음 명령어로 다시 볼 수 있습니다:

    brew info php

httpd.conf 파일에 대한 가이드가 포함되어 있습니다

```
Apache에서 PHP를 활성화하려면 httpd.conf에 다음을 추가하고 Apache를 재시작하세요:
    LoadModule php_module /opt/homebrew/opt/php/lib/httpd/modules/libphp.so

    <FilesMatch \.php$>
        SetHandler application/x-httpd-php
    </FilesMatch>

마지막으로 DirectoryIndex에 index.php가 포함되어 있는지 확인하세요
    DirectoryIndex index.php index.html
```

### phpmyadmin

    brew install phpmyadmin

httpd.conf에 대한 가이드도 확인하세요

```
Apache에서 phpMyAdmin을 활성화하려면 httpd.conf에 다음을 추가하고
Apache를 재시작하세요:
    Alias /phpmyadmin /opt/homebrew/share/phpmyadmin
    <Directory /opt/homebrew/share/phpmyadmin/>
        Options Indexes FollowSymLinks MultiViews
        AllowOverride All
        <IfModule mod_authz_core.c>
            Require all granted
        </IfModule>
        <IfModule !mod_authz_core.c>
            Order allow,deny
            Allow from all
        </IfModule>
    </Directory>
```

### apache2

phpmyadmin은 웹 서버가 필요하며, Mac에는 내장 apache2가 있지만
homebrew로 별도 설치하는 것을 권장합니다

    brew install httpd

`/opt/homebrew/etc/httpd`에서 `httpd.conf` 편집

- 쉽게 접근하기 위해 포트를 80으로 변경

        Listen 80
- 이름을 localhost로 변경

        ServerName localhost
- php 설치 후 받은 가이드를 적용, DirectoryIndex를 검색하여 index.php를 추가하고 가이드에 따라 줄을 추가
- phpmyadmin 설치 후 가이드를 적용, 파일에 줄을 추가

웹 서버 시작

    brew services start httpd

http://localhost/phpmyadmin URL로 접속하여 phpmyadmin이 동작하는지 확인

MySQL에서 설정한 root와 비밀번호로 로그인

## 데이터베이스 설정

phpmyadmin을 사용하거나 쿼리로 게임 데이터베이스를 생성해야 합니다

주의할 점은 문자셋입니다

다음 명령어는 최대 4바이트의 utf8과 대소문자 구분 없는 정렬을 지정합니다

```sql
CREATE DATABASE fs1_game CHARACTER SET = utf8mb4 COLLATE = utf8mb4_unicode_ci;
```
