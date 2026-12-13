# Offline DLC checks for projected blocks

The Torch plugin saves the DLC app IDs verified by the game server when a player joins. Each owner must join once after installation. A change to the player's licenses takes effect in the offline cache on their next join. The snapshot has no time limit. A failed verification or an empty result clears the previous snapshot for that player.

For automated welding, the identity passed to the projector is the welder owner's. The fallback runs only during a server-local `MyProjectorBase.BuildInternal` call. Both the projector and grid check DLC through `MySessionComponentDLC.HasClientDLC`. A negative result can change only for the matching offline owner and an app ID in their snapshot. Normal placement, client requests and online users keep the game's result.

`OfflineProjectionDlc.json` lives in the plugin storage directory. It contains Steam IDs and DLC app IDs. Keep this file private and writable only by trusted administrators and Torch. Changes are saved every 300 simulation ticks and on session unload. An unreadable file starts an empty cache. To reset it, stop Torch and move the file out of plugin storage.

## Verification

Run the following from the repository root in a Visual Studio Developer PowerShell with a .NET Framework C# compiler. The test uses Harmony and Newtonsoft.Json from the plugin build and simulates game calls. Run the test in a separate process.

```powershell
$out = 'TorchPlugin\bin\Release'
csc.exe /nologo /langversion:7.3 /platform:x64 "/out:$out\OfflineDlcTests.exe" "/r:$out\0Harmony.dll" "/r:$out\Newtonsoft.Json.dll" TorchPlugin\OfflineDlcCache.cs tests\OfflineDlcTests.cs
if ($LASTEXITCODE -eq 0) { & "$out\OfflineDlcTests.exe" }
```

For an in-game check, have a player join and set up a ship welder with a projection containing an owned DLC block, an unowned DLC block and a vanilla block. Provide components and keep the grid active. Disconnect the owner, save and restart Torch. Before the owner reconnects, run the welder. The owned and vanilla blocks should place. The unowned block should remain projected. Repeat with the owner online to check vanilla behavior.
