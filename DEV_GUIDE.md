# Lethal Company Mod Development Guide

This workspace is pre-configured for **BepInEx 5** modding on **Lethal Company** (Unity `2022.3.62`). It uses **Harmony** for runtime patching and **BepInEx.AssemblyPublicizer.MSBuild** so you can read and patch private/internal game members directly without altering any game files on disk.

---

## 1. Your Environment & Project Layout

Detected on this machine:
- **IDE**: Visual Studio 2022 Community (`C:\Program Files\Microsoft Visual Studio\2022\Community`)
- **.NET SDK**: `8.0.407` and `9.0.312`
- **Game Install**: `C:\Program Files (x86)\Steam\steamapps\common\Lethal Company` (Unity `2022.3.62`)
- **Mod Manager**: Thunderstore Mod Manager (`%APPDATA%\Thunderstore Mod Manager\DataFolder\LethalCompany`) with BepInEx `5.4.23.5` installed in your existing profiles (`Default`, `LethalCompanyV1`, `LethalCompanyV2`). **Do not touch your play profiles** — create a separate `Dev` profile for testing (see Section 3).

Workspace files:
- `BGPTweaks.sln` — Open this in Visual Studio 2022.
- `nuget.config` — Configures NuGet feeds (`nuget.org` and `nuget.bepinex.dev`).
- `Directory.Build.props` — Shared `GameDir` / `ManagedDir` paths (and optional local override import).
- `Directory.Build.props.user.example` — Copy to `Directory.Build.props.user` (gitignored) to enable automatic DLL deployment on build.
- `src/BGPTweaks/BGPTweaks.csproj` — `netstandard2.1` project referencing BepInEx 5, publicized `Assembly-CSharp.dll`, Unity modules, Netcode for GameObjects, TextMeshPro, InputSystem, and Facepunch.Steamworks.
- `src/BGPTweaks/Plugin.cs` — Mod entry point (`BaseUnityPlugin`) that initializes config and applies Harmony patches.
- `src/BGPTweaks/Config/ModConfig.cs` — Strongly typed `BepInEx.Configuration` entries for all planned features.
- `src/BGPTweaks/Patches/MenuStartupPatch.cs` — Minimal smoke-test patch on `MenuManager.Start` confirming everything compiles and hooks cleanly.

---

## 2. Unity Dev → Lethal Company Modding Primer

Coming from Unity, most concepts map directly — the main difference is that you compile a standalone `.dll` loaded into the existing game instead of pressing Play in the Editor.

| Unity Concept | Modding Equivalent | Notes |
| --- | --- | --- |
| Bootstrapper `MonoBehaviour` | `BaseUnityPlugin` (`Plugin.cs`) | BepInEx attaches your plugin to a persistent `GameObject` before the first scene loads and calls `Awake()`. You still have `Update()`, `Start()`, `OnDestroy()`, coroutines, etc. |
| Editing a script directly | **Harmony** (`HarmonyLib`) | Runtime method hooks applied via `_harmony.PatchAll()`. You never edit `Assembly-CSharp.dll` on disk. |
| Changing a field to `public` | `BepInEx.AssemblyPublicizer.MSBuild` | Automatically generates a publicized compile-time copy of `Assembly-CSharp.dll` (`Publicize="true"` in `.csproj`). Requires `<AllowUnsafeBlocks>true</AllowUnsafeBlocks>`. |
| Project Settings / ScriptableObject config | `BepInEx.Configuration.ConfigFile` | `Config.Bind(...)` creates and persists a human-editable `.cfg` file under `BepInEx\config\`. |
| Unity Editor Hierarchy & Inspector | **UnityExplorer** (optional mod) | Live in-game object browser, component inspector, and C# REPL — invaluable for inspecting `MenuManager` and `HUDManager` canvases. |
| Reading source code | **ILSpy** (decompiler) | Point it at `Lethal Company_Data\Managed\Assembly-CSharp.dll` to read exact game logic and method signatures before writing patches. |

### Harmony Patch Types
- **`[HarmonyPrefix]`**: Runs *before* the game method. Return `false` to skip the original method (use sparingly for compatibility), or modify parameters via `ref`.
- **`[HarmonyPostfix]`**: Runs *after* the game method. Ideal for reacting to state changes, initializing UI, or adjusting `__result`.
- **`[HarmonyTranspiler]`**: Rewrites IL instructions mid-method. Powerful when a prefix/postfix isn't granular enough, though more fragile across game updates.

Inside a patch, Harmony injects `__instance` (the `this` object for instance methods), `__result` (return value), and any method parameters by exact name.

### Essential Extra Tools (Recommended)
- **ILSpy**: Install from GitHub or via `dotnet tool install -g ilspycmd` / Microsoft Store. Use it to inspect `Assembly-CSharp.dll`.
- **UnityExplorer** (BepInEx 5 build): Add to your `Dev` Thunderstore profile to inspect UI hierarchy, `RectTransform` anchors, fonts, and live field values in-game.

---

## 3. First Build & Test Workflow

1. **Create an isolated `Dev` profile in Thunderstore Mod Manager**
   - Keep `Default`, `LethalCompanyV1`, and `LethalCompanyV2` untouched.
   - Add a new profile named `Dev` and install only `BepInExPack` (plus optionally `UnityExplorer`).
2. **Enable the BepInEx console window**
   - Launch the `Dev` profile once so BepInEx generates its config files, then open:
     `%APPDATA%\Thunderstore Mod Manager\DataFolder\LethalCompany\profiles\Dev\BepInEx\config\BepInEx.cfg`
   - Under `[Logging.Console]`, set `Enabled = true`.
3. **Enable auto-deploy on build**
   - Copy `Directory.Build.props.user.example` to `Directory.Build.props.user`.
   - Uncomment `<DeployPluginsDir>` and confirm it points to:
     `$(APPDATA)\Thunderstore Mod Manager\DataFolder\LethalCompany\profiles\Dev\BepInEx\plugins\BGPTweaks`
4. **Build**
   - Open `BGPTweaks.sln` in Visual Studio 2022 and build (`Ctrl+Shift+B`), **or** run from the repo root:
     ```powershell
     dotnet build
     ```
5. **Run & Verify**
   - Click **Start modded** on your `Dev` profile in Thunderstore.
   - In the BepInEx console window, look for:
     ```text
     [Info   :BGPTweaks] BGPTweaks v0.1.0 (BGPTweaks) loaded.
     [Info   :BGPTweaks] Main menu loaded (MenuManager.Start).
     ```
   - To edit settings without UI yet, check `BepInEx\config\BGPTweaks.cfg` after the first run.

---

## 4. Feature Implementation Roadmap

Below is how each of your 10 planned features maps onto verified Lethal Company classes in `Assembly-CSharp.dll`. Always double-check exact method bodies in **ILSpy** before patching.

### Difficulty Tweaks & Host Lobby UI

1. **Host Lobby Menu UI** (`MenuManager`)
   - Key members: `hostSettingsPanel`, `HostSettingsScreen`, `ClickHostButton`, `ConfirmHostButton`, `lobbyNameInputField`, `startHostButton`.
   - **UI approach**: For simple toggles, checkboxes, and numeric inputs, cloning existing UI controls or building UGUI elements programmatically in `MenuManager.Start` / `ClickHostButton` is fast and avoids Unity Editor setup. If you later want a complex layout, you can build an AssetBundle in Unity `2022.3.62` and load it at runtime.
   - **Multiplayer sync**: Store the active lobby's chosen settings in a static state class (host writes from UI / `ModConfig`). Sync host → clients via Unity NGO's built-in `NetworkManager.Singleton.CustomMessagingManager` (named message handler) — this avoids requiring `Evaisa.NetcodePatcher` or extra networking dependencies for simple config payloads.

2. **Starting Ship Upgrades (Checkbox List)** (`StartOfRound`)
   - Key members: `unlockablesList` (entries are `UnlockableItem` with `unlockableName`, `unlockableType`, `alreadyUnlocked`, `hasBeenUnlockedByPlayer`), `UnlockShipObject`, `LoadUnlockables`, `SyncShipUnlockablesClientRpc`.
   - Populate checkboxes dynamically from `unlockablesList` (or a curated filter for upgrades vs. cosmetics).
   - Apply only when starting a **new save** (not overwriting an existing save when reloading), and sync to clients.

3. **Starting Cash** (`Terminal`)
   - Key members: `startingCreditsAmount`, `groupCredits`, `SyncGroupCreditsClientRpc`.
   - Apply on new save initialization (server/host authoritative) and ensure `SyncGroupCreditsClientRpc` broadcasts the starting value.

4. **Starting Quota** (`TimeOfDay`)
   - Key members: `quotaVariables` (`startingQuota`), `profitQuota`, `SyncNewProfitQuotaClientRpc`.
   - Override `startingQuota` / `profitQuota` only for a new save (when `timesFulfilledQuota == 0` and fresh file), then sync to clients.

5. **Scrap Lost on Wipe Toggle** (`StartOfRound` / `RoundManager`)
   - Key members: `StartOfRound.ShipLeave`, `StartOfRound.ReviveDeadPlayers`, and `RoundManager.DespawnPropsAtEndOfRound` (inspect this method in ILSpy for the `allPlayersDead` check).
   - When `LoseScrapOnWipe` is `false`, guard the scrap-despawn branch triggered by a full party wipe while still allowing normal round-end cleanup.

6. **Equipment Lost on Death Toggle** (`PlayerControllerB` / `StartOfRound`)
   - Key members: `PlayerControllerB.KillPlayer`, `PlayerControllerB.DropAllHeldItems`, `StartOfRound.ReviveDeadPlayers`.
   - Distinguish **equipment** (`!item.itemProperties.isScrap`) from **scrap** (`item.itemProperties.isScrap`).
   - Think carefully about multiplayer sync: items held when dying normally get dropped via RPCs (`DropAllHeldItemsAndSync` / `PlaceObjectServerRpc`). Either intercept which slots get dropped on death and keep them across revive, or save/re-equip non-scrap items on `ReviveDeadPlayers` without duplicating objects in the world.

7. **Adjustable Death Financial Penalty** (`HUDManager`)
   - Key members: `HUDManager.ApplyPenalty(int playersDead, int bodiesInsured)`, `Terminal.groupCredits`, `EndOfGameStatUIElements` (`penaltyAddition`, `penaltyTotal`).
   - Vanilla deducts `20%` per unrecovered body and `8%` (`20% / 2.5`) per recovered body from `Terminal.groupCredits`. Replace with separate configurable percentages (`DeathPenaltyUnrecoveredPercent`, `DeathPenaltyRecoveredPercent`), supporting `0` to disable either or both.

### Player UI & Economy

8. **Middle-of-Screen Dot** (`HUDManager`)
   - Key members: `HUDManager.Start`, `HUDContainer`, `hudHidden`, `currentSpecialMenu`.
   - Create a small centered `UnityEngine.UI.Image` under `HUDContainer` with `raycastTarget = false`.
   - Hide it when the player is in menus, terminal (`PlayerControllerB.inTerminalMenu`), special menus, or dead/spectating.

9. **Inventory Slot Scrap Value** (`HUDManager` / `PlayerControllerB`)
   - Key members: `HUDManager.itemSlotIconFrames`, `HUDManager.itemSlotIcons`, `PlayerControllerB.ItemSlots`, `GrabbableObject.scrapValue`, `Item.isScrap`.
   - Add one child `TextMeshProUGUI` label per slot frame (styled to match the game's TMP font — grab the font asset from `HUDManager.clockNumber.font`).
   - Update when slots change or when picking up/dropping items, showing the credit value only when `item != null && item.itemProperties.isScrap && item.scrapValue > 0`.

10. **Auto-Swap Lowest Scrap When Full** (`PlayerControllerB`)
   - Key members: `PlayerControllerB.BeginGrabObject`, `PlayerControllerB.FirstEmptyItemSlot`, `PlayerControllerB.ItemSlots`, `PlayerControllerB.hoveringOverItem`, `PlayerControllerB.DiscardHeldObject` (inspect exact discard method name in ILSpy — also check `DropHeldItem` / `PlaceGrabbableObject`), `SwitchToItemSlot`.
   - When `FirstEmptyItemSlot() == -1` and the targeted object is scrap:
     - Find the slot holding the lowest `scrapValue` scrap item.
     - Account for **two-handed items** (you cannot swap away a one-handed item while carrying a two-handed item, or pick up a two-handed item without matching slot state).
     - Respect client/server RPC ordering: switch slot → discard/drop → wait or trigger grab once the slot is actually free (a small coroutine or sequenced call prevents desyncs).

11. **Ship Scrap Value Next to Clock** (`HUDManager` / `StartOfRound`)
    - Key members: `HUDManager.Clock`, `HUDManager.clockNumber`, `HUDManager.SetClockVisible`, `StartOfRound.GetValueOfAllScrap` (check its parameters and whether it counts only ship scrap).
    - Create a `TextMeshProUGUI` element anchored to the right of `HUDManager.Clock` using `clockNumber.font`.
    - Only display when the local player is inside the ship (`GameNetworkManager.Instance.localPlayerController.isInHangarShipRoom`) and update on a light timer (e.g., every 0.25–0.5s) or on item pickup/drop events instead of scanning the scene every frame.

12. **Keys Sell for 3 & Tools Sell for Half Purchase Price** (`DepositItemsDesk` / `Terminal` / `KeyItem`)
    - Key members: `DepositItemsDesk.PlaceItemOnCounter`, `DepositItemsDesk.SellItemsOnServer`, `KeyItem`, `Terminal.buyableItemsList`, `Item.creditsWorth`, `GrabbableObject.scrapValue`.
    - **Important pitfall**: Avoid blindly flipping `itemProperties.isScrap = true` globally on keys and tools! That would cause them to be counted in ship scrap totals, quota scanners, wipe loss, and equipment-loss checks.
    - Instead, track sellability at the Company desk (`DepositItemsDesk`) and compute the sell price explicitly:
      - `KeyItem` → `ModConfig.KeySellValue.Value` (default `3`).
      - Purchased tools (matching `Terminal.buyableItemsList` / `item.creditsWorth`) → `Mathf.RoundToInt(basePrice * ModConfig.ToolSellValueMultiplier.Value)` (default `0.5f`).
      - Also decide whether "purchase price" means base `Item.creditsWorth` or the discounted sale price paid on the terminal when `itemSalesPercentages` was active.

---

## 5. Handy Commands

```powershell
# Restore & build Debug
dotnet build

# Build Release
dotnet build -c Release

# Clean build artifacts
dotnet clean
```
