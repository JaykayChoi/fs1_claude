<!-- Claude: Not currently linked from MEMORY.md/go.md/client.md. Link from go.md when needed. -->

# Setup MySQL

## Apple Silicon Mac

Explains how to install mysql and phpmyadmin by homebrew

phpmyadmin is recommended tool to manage mysql database

### homebrew

[Mac package manager](https://brew.sh)

### MySQL

Install

    brew install mysql

Start service

    brew services start mysql

Setup `root` password as `sq123$`

    mysql_secure_installation

### php

Mac has built-in php, but install it for the management

    brew install php

You can see the guide after an installation, but you can see it again by the following command,

    brew info php

Note that it has the guide about httpd.conf file

```
To enable PHP in Apache add the following to httpd.conf and restart Apache:
    LoadModule php_module /opt/homebrew/opt/php/lib/httpd/modules/libphp.so

    <FilesMatch \.php$>
        SetHandler application/x-httpd-php
    </FilesMatch>

Finally, check DirectoryIndex includes index.php
    DirectoryIndex index.php index.html
```

### phpmyadmin

    brew install phpmyadmin

Also, you can see the guide about httpd.conf

```
To enable phpMyAdmin in Apache, add the following to httpd.conf and
restart Apache:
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

phpmyadmin requires a web server, and Mac has intrinsic apache2,
but it is recommended to install another one by homebrew

    brew install httpd

edit `httpd.conf` in `/opt/homebrew/etc/httpd`

- Change port to 80 to access easily

        Listen 80
- Change name to localhost

        ServerName localhost
- Apply the guide you get after php installation,
search DirectoryIndex, append index.php, and add lines according to the guide
- Apply the guide after phpmyadmin installation, add lines to the file

Start web server

    brew services start httpd

Check phpmyadmin works by accessing to the URL http://localhost/phpmyadmin

Login with root and the password you set in MySQL

## Database Setup

You should create the game database by using phpmyadmin or by the query

The only thing to care is character set

Following command instructs maximum 4 bytes of utf8 and case insensitive ordering

```sql
CREATE DATABASE fs1_game CHARACTER SET = utf8mb4 COLLATE = utf8mb4_unicode_ci;
```
