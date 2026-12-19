# Offline DLC and skin checks for projected blocks

The Torch plugin saves the DLC app IDs verified by the game server when a player joins. Each owner must join once after installation. A change to the player's licenses takes effect in the offline cache on their next join. The snapshot has no time limit. A failed verification or an empty result clears the previous snapshot for that player.

For automated welding, the identity passed to the projector is the welder owner's. The fallback runs only during a server-local `MyProjectorBase.BuildInternal` call. Both the projector and grid check DLC through `MySessionComponentDLC.HasClientDLC`. A negative result can change only for the matching offline owner and an app ID in their snapshot. Normal placement, client requests and online users keep the game's result.

The game checks inventory ownership before checking the skin's DLC. After `UpdateClientGameInventory`, the plugin copies asset IDs from the server's verified inventory set. A replacement set removes missing skins, including all skins when the set is empty. An unavailable inventory leaves the last verified snapshot in place. Like the DLC snapshot, it has no time limit. Owners must connect and sync inventory after installing the skin update. Existing DLC entries alone cannot establish skin ownership.

During the same server-local projection scope, a failed `HasClientItem` check can use a matching offline owner's saved asset ID. The game's subsequent DLC check still runs. This affects new placements only. Existing unskinned blocks keep their current appearance.

The plugin storage directory holds `OfflineProjectionDlc.json` (Steam IDs and DLC app IDs) and `OfflineProjectionSkins.json` (Steam IDs and asset IDs). Keep both files private and writable only by trusted administrators and Torch. Changes are saved every 300 simulation ticks and on session unload. Each file loads independently. An unreadable file starts an empty cache. To reset a cache, stop Torch and move its file out of plugin storage.

## Torch patch compatibility

`ProjectionOwnerScope` registers a Torch patch shim for the five-argument `MyProjectorBase.BuildInternal`. Torch runs BlockLimiter's prefix before the wrapped method body. A denied build skips the body. An allowed build stores the owner for local requests and starts the diagnostic sample. A `finally` block restores the previous state even if nested construction throws. Keep this method under one patch manager. Applying a separate Harmony patch to it risks losing either the owner scope or BlockLimiter's checks when the other manager commits.

## SRS BASE A placement diagnostics

Search the Torch log for `ProjectionSkinTrace`. The startup message identifies the target grid, 115878029101214498. Each sample follows one synchronous projector build. The trace logs up to three examples per owner status and outcome per UTC minute. Sample counts do not measure total construction.

Expect `torchScopeRegistered=True` at startup. This confirms registration only. On the target grid, a projected grid request without a sample independently logs `outcome=missing-projector-scope`. Check the placement path and patch registration if this appears. A refusal by BlockLimiter before entering the method body produces no placement sample.

| Field | Observation |
|---|---|
| `projected` | Skin of the projected slim block at the start of BuildInternal |
| `requested` | Skin passed from the projector to the grid |
| `accepted` | Skin passed to BuildBlockSuccess by the grid |
| `actual` | Skin on the returned block immediately after construction |

`empty` means the game supplied an empty skin. A dash means the stage was not observed. Compare `owner` against `scopeOwner` at grid entry and the resolved `steam` against `sender`. Check `local` and `status` for fallback eligibility. The DLC counters cover calls observed by the existing DLC patch, including cached successes and remaining denials. The trace makes no additional inventory or license requests. A preserved skin could still be changed later. After collecting a reproduction, remove the temporary diagnostics or retarget the grid constant for a separate investigation.

## Verification

Run the following from the repository root in a Visual Studio Developer PowerShell after a Release build. The separate test process uses Torch PatchManager, Harmony and VRage with a simulated projector and limit prefix. The test's simulated event context intentionally shadows the game type (CS0436).

```powershell
$torch = 'C:\Torch\server'
$out = 'TorchPlugin\obj\SkinTests'
New-Item -ItemType Directory -Force $out | Out-Null
Copy-Item TorchPlugin\bin\Release\0Harmony.dll,TorchPlugin\bin\Release\Newtonsoft.Json.dll,"$torch\DedicatedServer64\VRage.dll","$torch\DedicatedServer64\VRage.Library.dll","$torch\DedicatedServer64\VRage.Math.dll" -Destination $out
csc.exe /nologo /nowarn:0436 /langversion:7.3 /platform:x64 "/out:$out\OfflineDlcTests.exe" "/r:$torch\netstandard.dll" "/r:$torch\Torch.dll" "/r:$torch\Torch.API.dll" "/r:$out\0Harmony.dll" "/r:$out\Newtonsoft.Json.dll" "/r:$out\VRage.dll" "/r:$out\VRage.Library.dll" "/r:$out\VRage.Math.dll" TorchPlugin\OfflineDlcCache.cs TorchPlugin\ProjectionOwnerScope.cs TorchPlugin\ProjectionSkinDiagnostics.cs tests\OfflineDlcTests.cs
if ($LASTEXITCODE -eq 0) { & "$out\OfflineDlcTests.exe" $torch }
```

For an in-game check, have a player who owns Economy and Silver Armor join and set up Build & Repair with a projection containing Silver Armor on a vanilla block and an owned DLC block. Include an unowned DLC block as a control. Confirm the owner's skin snapshot includes `Silver_Armor`. Provide components and keep the grid active. Disconnect the owner, save and restart Torch. Before the owner reconnects, run the welder. The owned and vanilla blocks should place with Silver Armor. The unowned block should remain projected. Repeat with the owner online to check vanilla behavior.
