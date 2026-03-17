# Server Coding Guide

This is a place where you can find important points to be aware of and useful tips.

## Coding Flow of API

### Read packet and validate it

### Read session and validate the state with the packet

    session.Default(c)
    ...

### Save to the database

Don't touch anything in the session at this stage.
If saving to the database fails, the cache status of the session is broken

### Save to the session

Apply changes to the session.

### Send packet

## About the Store and the Cache

The session object(session.FSession) has the store object(genv.FStore) and the store has all
the game data of the player and the store is cached.

So all the game information of the player from the database should be kept in the store.
When you create new field in the store, keep in mind that this should be pointer. 
The slice and the map is naturally pointers.

### status API

Define "status" API for the new information or content.
Here, you check if the pointer is nil or not. If nil, you should read from the database 
and populate the field. If not, it is already set previously before it is returned to the cache.

You should talk with the client programmer so he can use the API at proper loading step.

### state validation

All other APIs except "status" should send following error when the pointer is nil;

    CodeInvalidState

Because the client should request "status" first before request other APIs.

## Locking order of lobbyd program

### Top: session.FSession

The handler in the session.go for APIs in the "/secure" locks the session.FSession
until the API finishes so you need to code with this in mind.

## Locking order of database tables

Parallel running transactions can be deadlocked or failed to run if accessing order of tables is not consistent
so the order should be defined when modifying.

You can easily search the transactions by

    gDbe.NewBatch()

Locking or accessing order of all the tables is defined here. If you make a new table, add it here.

1. **accounts**
2. **guests**
3. **apple_accounts**
4. **google_accounts**
5. **users**
6. nicknames
7. **vaults**
8. **items**
9. mail_histories
10. **mails**
11. gm_mails
12. detected_hacks
13. **shops**
14. **found_monsters**
15. **servers**
16. **heroes**
17. mate_commons
18. **mates**
19. **equips**
20. skills
21. weapon_masteries
22. maseki_alchemies
23. lumis
24. collections
25. public_coupons
26. job_quests
27. **jobs**
28. **festivals**
29. **passes_acc_reward**
30. **passes_quests**
31. **passes**
32. **quests**
33. **play_tracks**
34. **guide_quests**
35. **day_missions**
36. **hunt_wanted_quests**
37. **achievements**
38. **job_awaks**
39. **talents**
40. **rank_candidates**
41. **ranking_rewards**
42. **hunt_rewards**
43. **adventures**
44. mate_adventures
45. **hunts**
46. **summon_wass**
47. **summon_lvs**
48. **dg_ants**
49. dg_facilities
50. dg_shelters
51. dg_trainings
52. **daily_check_ins**
53. online_check_ins
54. **combat_presets**
55. maseki_presets
56. mate_presets
57. reset_contents
58. summon_events
59. summon_globals
60. **ad_tickets**
61. **item_tickets**
62. apple_receipts
63. google_receipts
64. hot_deals
65. domino_deals
66. friends
67. guilds
68. guild_raid_settings
69. guild_raid_progress
70. guild_raid_users
71. guild_raid_clear_rewards
72. battlefields
73. battlefield_results
74. roulettes
75. dp_transformed_items

## other cautions of database

### affected rows

MySQL used by the server doesn't have something like @@ROWCOUNT of MSSQL 
which reports exact count of matched rows in select/insert/update queries.

"clientFoundRows=true" is set when connecting to the MySQL and this reports the count of 
matched rows in update query so you can use following function in dbe.FEnv or dbe.FBatch 
if only one row is updated.

    ModifySingle

If you want to use;

    INSERT INTO ... ON DUPLICATE KEY ...

you should be careful of affected rows because the document in https://dev.mysql.com/doc/refman/8.0/en/insert-on-duplicate.html
says,

    With ON DUPLICATE KEY UPDATE, the affected-rows value per row is 1 if the row is inserted as a new row, 2 if an existing row is updated, and 0 if an existing row is set to its current values. If you specify the CLIENT_FOUND_ROWS flag to the mysql_real_connect() C API function when connecting to mysqld, the affected-rows value is 1 (not 0) if an existing row is set to its current values.

Use this;

    ModifyN

This function gets the expected count of rows and you usually give
the length of items inserted or updated

Finally, if you need not care of affected rows, use;

    Modify

This function is used when terminating the tests.

```ModifySingle``` and ```Modify``` should be used whenever possible because this prevents
the disasters of removing or updating all the records by mistake.

## Time

Time is stored in the database by datetime field.
As [database naming style](/go/README.md#database-naming-style), _dt suffix is used to denote it.
All the time values are stored and handled in local time zone of the server including the database.
So, setting time zone of server machines including the database is important.

We will service the game not globally in one location, but separated locally by each country.
Accordingly, all the time related configuration such as "content reset hour" is stated by local time.
Currently, the first country is South Korea and only "Asia/Seoul" time zone matters.

### loc=Local configuration

By default, MySQL uses UTC. When connecting with Go's MySQL driver, it converts times to UTC when executing queries.

Considering all the conversions involved, things can get unnecessarily complicated. To simplify, we decided to use the local timezone for everything.

Therefore, we explicitly specify loc=Local in the DSN to prevent any automatic timezone conversions.

Along with this, we configure the timezone of both the MySQL server and the machine running lobbyd to match the service region. For example, in Korea, both are set to Korea Standard Time.

### us & um

The suffix of _us in the packet or Us suffix in the source code notes it is the seconds elasped from unix epoch. Though the time is processed in the local time zone in the server, when communicating with the client, the time from unix epoch is used.

If unix epoch in millisecond is needed, use _um suffix.

### duration/interval

The go server uses time.Duration type to process or keep time interval. When communicating with the client, the duration in second or millisecond is used. In the packet, ```_sec``` or ```_ms``` suffix is used.

### Caution when inserting the current time into a DATETIME(0) Column

When creating a DATETIME column without specifying precision, it defaults to second-level precision.
If more precision is needed, you can use something like DATETIME(3) to store values with millisecond precision.

For content that requires elapsed time tracking, using seconds is usually clear and avoids misunderstandings.

However, when inserting the current time using time.Now(), the Go driver may round the value.
As a result, when you later read the value from the database and compare it to time.Now().Unix(), 
there may be a difference of one second.
This happens because Go’s Unix() function truncates the time rather than rounding it.

To avoid this and ensure consistent truncation, use dbe.UnixSecNow() instead.
