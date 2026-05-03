# QA Checklist

Pending test cases that have not yet been executed. Remove a case once it passes; add new cases as features are implemented.

---

## ManufactoryPopup

**When to run:** After any change to `PopupViewBase`, `PopupManager`, `HudManager`, `FacilityClickHandler`, `ManufactoryPopupView`, or `MainView`.

**Prerequisites:** Server running, logged in, HomesteadScene loaded, at least one Manufactory facility with `State >= Producing` exists in FacilityStore.

| ID | Description | Expected |
|----|-------------|----------|
| TC-01 | Click Manufactory facility (State ≥ Producing) | Popup appears; title = facility name; recipe list has ≥1 row; 3 character cards (Mari, Kai, Lena); no red errors |
| TC-02 | Click × close button | Popup closes; no red errors |
| TC-03 | Click dark backdrop area outside panel | Popup closes |
| TC-04 | Click inside panel content area | Popup stays open (StopPropagation working) |
| TC-05 | Press Escape with popup open | Popup closes; build catalog does NOT toggle |
| TC-06 | Press Escape — no popup, catalog closed | `ToggleMenu()` fires (existing behavior) |
| TC-07 | Press Escape — no popup, catalog open | Catalog closes; menu does NOT toggle |
| TC-08 | Click non-Manufactory facility | No popup opens |
| TC-09 | Click Manufactory with State < Producing | No popup opens (FacilityClickHandler not attached) |
| TC-10 | `PopupManager.ForceCloseAll()` via unity-cli | Returns `ok`; no exceptions in Console |

```bash
# TC-10 command
unity-cli exec "
var pm = UnityEngine.Object.FindAnyObjectByType<FS1.Core.Popup.PopupManager>();
pm.ForceCloseAll();
return \"ok\";
" --usings "FS1.Core.Popup"

# Check for errors after any case
unity-cli console --type error --lines 20
```
