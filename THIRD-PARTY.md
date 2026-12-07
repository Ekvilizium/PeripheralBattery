# Third-party software and protocol sources

PeripheralBattery uses Windows APIs and can read some USB receivers through two optional Windows x64 executables. The executables run as separate processes. Their license and source information travels with the full Windows archive.

| Component | Version and source | Local notice |
| --- | --- | --- |
| BatteryTray | [2.4.2](https://github.com/qu1ncky/BatteryTray/releases/tag/v2.4.2), MIT | [License](ThirdParty/BatteryTray/LICENSE) and [third-party notices](ThirdParty/BatteryTray/THIRD_PARTY_NOTICES.md) |
| HeadsetControl | [4.3.0](https://github.com/Sapd/HeadsetControl/releases/tag/4.3.0), GNU GPL v3 | [License](ThirdParty/HeadsetControl/LICENSE) and [source and build details](ThirdParty/HeadsetControl/SOURCE.md). The full Windows archive includes the source of the executable and its statically linked dependencies. |

## Native implementation references

| Project | Use | License notice |
| --- | --- | --- |
| [razer-barracuda-x-battery](https://github.com/mehdibouchami/razer-barracuda-x-battery) | Barracuda X packet layout and battery calibration | [MIT](docs/licenses/razer-barracuda-x-battery.txt) |
| [G321 Studio](https://github.com/gleyssonsc/g321-studio) | Logitech G321 receiver communication | [MIT](docs/licenses/g321-studio.txt) |
| [g435-battery-percentage](https://github.com/portyporty/g435-battery-percentage) | Logitech G435 receiver communication and voltage estimates | [MIT](docs/licenses/g435-battery-percentage.txt) |
| [HaloBattery](https://github.com/HeyOkay/HaloBattery) | USB and controller protocol documentation | [MIT](docs/licenses/halobattery.txt) |
| [Microsoft PowerToys](https://github.com/microsoft/PowerToys) | Modern Windows taskbar accessibility structure | [MIT](docs/licenses/powertoys.txt) |

[Compatibility references](COMPATIBILITY.md) link to additional model catalogs and protocol captures. The licenses of third-party projects apply to their respective material.
