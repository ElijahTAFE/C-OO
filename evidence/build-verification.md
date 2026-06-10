# Build Verification

Date: 10 June 2026

## Command

```bash
env AVALONIA_TELEMETRY_OPTOUT=1 dotnet build OOTafeProject.csproj --no-restore
```

## Result

```text
OOTafeProject -> /Users/elijah/Documents/OOTafeProject/bin/Debug/net10.0/OOTafeProject.dll

Build succeeded.
    0 Warning(s)
    0 Error(s)
```

## Notes

- The environment variable was used during verification so the Avalonia build task would not try to write telemetry outside the workspace.
- This confirms the application builds successfully from the current project folder.
