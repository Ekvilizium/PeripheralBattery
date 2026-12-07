# Сторонні компоненти та джерела протоколів

PeripheralBattery використовує API Windows і може читати дані деяких USB-приймачів через два допоміжні модулі Windows x64. Модулі працюють як окремі процеси. Повний архів Windows містить їхні ліцензії та відомості про вихідний код.

| Компонент | Версія та джерело | Ліцензійні відомості |
| --- | --- | --- |
| BatteryTray | [2.4.2](https://github.com/qu1ncky/BatteryTray/releases/tag/v2.4.2), MIT | [Ліцензія](ThirdParty/BatteryTray/LICENSE) · [Ліцензії залежностей](ThirdParty/BatteryTray/THIRD_PARTY_LICENSES.md) · [Повідомлення про сторонні компоненти](ThirdParty/BatteryTray/THIRD_PARTY_NOTICES.md) |
| HeadsetControl | [4.3.0](https://github.com/Sapd/HeadsetControl/releases/tag/4.3.0), GNU GPL v3 | Повний архів містить вихідний код цього модуля та його статично скомпонованих залежностей. [Ліцензія](ThirdParty/HeadsetControl/LICENSE) · [Вихідний код і збирання](ThirdParty/HeadsetControl/SOURCE.md) |

## Джерела вбудованої підтримки

| Проєкт | Використання | Ліцензія |
| --- | --- | --- |
| [razer-barracuda-x-battery](https://github.com/mehdibouchami/razer-barracuda-x-battery) | Формат пакетів Barracuda X і калібрування батареї | [MIT](docs/licenses/razer-barracuda-x-battery.txt) |
| [G321 Studio](https://github.com/gleyssonsc/g321-studio) | Протокол зв’язку з приймачем Logitech G321 | [MIT](docs/licenses/g321-studio.txt) |
| [g435-battery-percentage](https://github.com/gleyssonsc/g435-battery-percentage) | Зв’язок із приймачем Logitech G435 та оцінка заряду за напругою | [MIT](docs/licenses/g435-battery-percentage.txt) |
| [HaloBattery](https://github.com/HeyOkay/HaloBattery) | Документація USB і протоколів ігрових контролерів | [MIT](docs/licenses/halobattery.txt) |
| [Microsoft PowerToys](https://github.com/microsoft/PowerToys) | Структура сучасної панелі завдань Windows в API доступності | [MIT](docs/licenses/powertoys.txt) |

Ліцензії сторонніх проєктів застосовуються до їхніх відповідних матеріалів. [Додаткові каталоги моделей і описи протоколів](COMPATIBILITY.md)
