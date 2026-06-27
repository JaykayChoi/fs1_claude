package gconf

import "sync/atomic"

// Cheat runtime flags — lobbyd-only, toggled at runtime by route/cheat. These are NOT
// cvar config (the cvar hot-reload subsystem moved to the shared fs1/cvar package);
// they are pure in-process runtime state with no config file behind them, so they
// stay in lobbyd's own gconf.
var CheatSpawnUnique atomic.Bool
var CheatSpawnRare atomic.Bool
var CheatBypassConsumeCash atomic.Bool
var CheatBypassConsumeAd atomic.Bool
var CheatBypassDgAntLock atomic.Bool
var CheatBypassDgAntInvestPack atomic.Bool
var CheatBypassTicketWaitTime atomic.Bool
var CheatBypassDgEventLock atomic.Bool
var CheatBypassOAuth atomic.Bool
var CheatBypassEmailCodeSend atomic.Bool
var CheatBypassArenaRestriction atomic.Bool
var CheatBypassMonthlySchedule atomic.Bool
