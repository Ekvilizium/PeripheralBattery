# Preparing a Windows release

## Build and verify

Use `package.ps1` on Windows with .NET Framework 4.8. It builds the application, checks the pinned hashes of both optional helper executables, and compares the contents of the ZIP with the staging files. By default it writes `dist/PeripheralBattery-Windows.zip` and `dist/PeripheralBattery-Windows.sha256`.

```powershell
.\package.ps1
```

A source checkout can be built with `build.ps1`. To package it without either helper, run `package.ps1 -WithoutBackends`. This produces `PeripheralBattery-Windows-Core.zip`, which uses the Windows battery sources and built-in profiles.

To assemble the full archive from a checkout, place `BatteryTray.exe` in `ThirdParty/BatteryTray` and `headsetcontrol-windows-x86_64.exe` in `ThirdParty/HeadsetControl`. The packaging script verifies both files against the versions expected by the application. [BatteryTray 2.4.2 executable](https://github.com/qu1ncky/BatteryTray/releases/download/v2.4.2/BatteryTray.exe) · [HeadsetControl 4.3.0 executable](https://github.com/Sapd/HeadsetControl/releases/download/4.3.0/headsetcontrol-windows-x86_64.exe) · [Notices and source information](../THIRD-PARTY.md)

1. Extract the full archive to a clean folder and run `PeripheralBattery.exe` as a regular user. Check first launch, the taskbar widget, settings, help, and exit.
2. Test on Windows 10 and Windows 11. Check a Bluetooth device, a USB receiver, unavailable charge, and changing a warning threshold. Include a gamepad and a wireless headset when available.
3. Upload the verified ZIP and its `.sha256` file to the release for the matching app version. The Git history should contain build and documentation files without generated ZIPs, EXEs, or user reports.

## Make the repository public

The owner chooses the terms for the application's own source and binaries. If the goal is open source, select a license and add its text to the root of the repository before announcing that others may modify or redistribute the app. Third-party notices describe the individual upstream projects. [GitHub license guide](https://docs.github.com/en/repositories/managing-your-repositorys-settings-and-features/customizing-your-repository/licensing-a-repository)

Review the repository history, release assets and attached reports before changing visibility.
