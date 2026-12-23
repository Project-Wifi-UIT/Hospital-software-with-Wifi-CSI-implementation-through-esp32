# Studio integration checks

Run from the repository root on Windows with the .NET 10 SDK, PowerShell 7.4 or later, a populated local NuGet cache and a desktop session. The windows are positioned offscreen. Run one instance per worktree.

    pwsh -NoProfile -STA -File tests/CSI/Transport/Invoke-StudioRegression.ps1

The script builds an isolated test executable in tests/CSI/Transport/obj/StudioRegression. It uses the shipped window factory with disposable settings, then sends synthetic frames through the real StudioSession and window dispatcher using a controlled backend. The two pages receive updates through their normal subscriptions. No settings are loaded from the user profile.

| Scenario | Evidence |
| --- | --- |
| Startup and connection | Registered pages, navigation and advancing synthetic sequences |
| Stalled UI | 4,096 ordered frames produce one delivery of the newest 128, exactly 3,968 drops and 64 prediction records |
| Backend EOF | End of stream transitions to Disconnected and clears observed endpoints, selection and the hidden monitor |
| Malformed event | A duplicate sequence transitions to Failed and clears both pages |
| Recovery | A new window and session accept fresh frames after the prior one closes. No automatic reconnect is assumed |
| Cancellation and shutdown | The pending channel read throws cancellation with its own token and the iterator exits while the channel remains open. Each backend starts, reads and disposes once, with no further UI events on the next dispatcher turn |

For byte-level protocol cases and process cleanup, also run the existing transport tests. Set $python to an absolute path to a local Python 3.11 executable.

    dotnet build tests/CSI/Transport -c Release -m:1 -nr:false -p:NuGetAudit=false --source "$HOME/.nuget/packages"
    dotnet tests/CSI/Transport/bin/Release/net10.0-windows/Transport.dll $python
    & $python -I -B tests/CSI/Transport/test_protocol.py

EOF means the backend stream ended. For missing links and device silence on a running stream, use TestMissingLinks and TestStaleDetection in tests/CSI/Devices/Program.cs. The Monitor and Devices projects also check plotted output, directional readings, clipping and keyboard use. The bounded collection checks here do not measure process memory or long-term resource use. Physical DPI, interactive use, real sensors and network services are outside this synthetic run.
