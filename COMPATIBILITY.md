# Сумісність пристроїв

Застосунок вибирає джерело даних залежно від підключення, USB VID:PID і можливостей пристрою. Якщо доступна лише категорія заряду, у списку показано категорію. Приблизний відсоток, зокрема розрахований за напругою батареї, позначено символом `≈`.

У каталозі наведено точні VID:PID пристроїв, приймачів і кабельних режимів. Позначка `direct` вказує на окрему обробку відповідного ID. Позначка `capability` означає, що результат залежить від можливостей моделі або режиму підключення. Один приймач може підтримувати кілька моделей, а одна модель може мати різні ID. Перевірка на обладнанні залежить від наявності відповідної ревізії. [Каталог вбудованих USB-профілів](USB-CATALOG.csv)

## Приймачі з окремою підтримкою

| Пристрій або сімейство | Підключення | Дані про батарею |
| --- | --- | --- |
| Razer Barracuda X (2022) | USB 2,4 ГГц, `1532:0550`, `1532:0552` | Відсоток від гарнітури або приблизний заряд за напругою |
| Logitech HID++ 2.0 | Logi Bolt, Unifying і дев’ять USB-приймачів LIGHTSPEED, зокрема G PRO X3 SUPERSTRIKE `046D:C54F` і його кабель `046D:C0A9` | Окремий запис для кожного пристрою, який відповів. Відсоток, категорія або напруга залежно від моделі |
| HyperX Cloud III S Wireless | USB 2,4 ГГц, `03F0:06BE`, `03F0:02CC` | Відсоток і стан заряджання, якщо доступний |
| Attack Shark X3 Pro та сумісні приймачі | USB 2,4 ГГц, `3151:402D`. Для X3 Pro також кабель `3151:402A` | Відсоток через приймач, живлення від USB для X3 Pro в кабельному режимі |
| Logitech G321 LIGHTSPEED | USB-приймач `046D:0B39` | Відсоток зі звіту приймача. Стан заряджання в цьому звіті відсутній |
| Logitech G435 LIGHTSPEED | USB-приймач Holtek `046D:0ADF` | Приблизний відсоток за напругою. Гарнітура опитується рідше, щоб зменшити кількість пробуджень |
| JBL Quantum 350 / 360 / 610 / 800, 520 / 520X / 650 / 650X / 850 / 950 / 950X | USB-приймачі. Для сімейств 520, 650, 850 і 950 також є підтримувані кабельні режими | Відсоток і стан заряджання за наявності цих даних у звіті |
| CHERRY MX 3.0S Wireless і PIXIU 75 | USB-приймачі `046A:00EA`, `046A:01E4`, кабель MX 3.0S `046A:00E3` | Відсоток та ознака живлення від USB, якщо її передає клавіатура |
| Arbiter Studio Akitsu, VAXEE, ZYGEN, Endgame Gear OP1w / XM2w 4K | USB-приймачі й кабельні режими з каталогу | Заряд і доступний стан живлення. Для Endgame Gear у кабельному режимі показано стан заряджання, оскільки проміжний відсоток ненадійний |
| Logitech G325 LIGHTSPEED, DARKRIM SHADOW, Akko Verge S9 Ultra | Приймачі `046D:0B21`, `3654:6901`, `36EB:1087` | Заряд гарнітури. Для DARKRIM рівень може змінюватися великими кроками |
| MSI VERSA PRO, STRIKE PRO, Red Square Alumix TKL | Приймачі `0DB0:1FC6`, `0DB0:1620`, `342D:E411` | Відсоток зі звіту пристрою |
| NZXT Lift Elite та Ninjutso Sora V3 | Приймачі `1E71:2101`, `093A:EB02`, кабелі `1E71:2129`, `093A:E010` | Заряд і доступний стан живлення |
| Press Play ICARUS V2 NearLink | Приймач `7768:6434` | Відсоток зі звіту миші |
| GameSir G7 Pro 8K, Cyclone 2, ASUS ROG Raikiri II, BEITONG KP40D | Підтримувані USB-приймачі й кабельні режими GameSir, приймачі ASUS `0B05:1C92` і BEITONG `20BC:515C` | Заряд через інтерфейс контролера |
| Flydigi Vader 5 Pro, Apex 5 та Apex 6 | USB `37D7:2401`, `37D7:2501`, `37D7:2502` | Приблизний заряд за шкалою контролера |
| 8BitDo Ultimate 2 Wireless, Pro 2/3, SN30 Pro та SF30 Pro | Підтримувані режими USB. Для Ultimate 2 також `2DC8:310B` і `2DC8:6012` | Заряд зі звіту контролера за наявності даних |
| Pulsar, VXE/ATK, VGN, Scyrox, Cougar, Hitscan, G-Wolves, Redragon, LAMZU, Zaopin, Corsair, HyperX | Вибрані версії CompX і HyperX Pulsefire Haste 2 `03F0:0D97` / `03F0:0F98` | Заряд через підтримувані USB-ID та інтерфейси. Ревізія визначається за ідентифікатором |

Номери Barracuda X у таблиці стосуються версії 2022 року. Ідентифікатор приймача можна знайти через **Перевірити підключення → USB‑пристрої → Показати звіт**. У звіті наведено назви та VID:PID пристроїв, які бачить Windows, зокрема пристроїв без даних про заряд.

Коли Windows виявляє USB-приймач Logitech G321, у діагностиці з’являється перевірка приймача. Вона показує, чи відповідає приймач на запит щодо заряду.

Дані про приймачі та протоколи звірено з каталогами й описами обміну через USB. [Solaar](https://github.com/pwr-Solaar/Solaar/blob/master/lib/logitech_receiver/base_usb.py) · [Logitech HID++](https://github.com/Logitech/cpg-docs) · [HaloBattery](https://github.com/HeyOkay/HaloBattery/blob/main/docs/protocols.md) · [Endgame Gear](https://github.com/johanneszab/vole/blob/main/re/PROTOCOL.md) · [Logitech G435](https://github.com/gleyssonsc/g435-battery-percentage) · [JBL Quantum](https://github.com/ferloom/Wireless-Device-Battery-Monitor/pull/443)

## Додаткові моделі у Windows x64

- BatteryTray 2.4.2 доповнює показники для підтримуваних USB-пристроїв, зокрема приймачів SteelSeries Arctis і Rival, Corsair Slipstream, ASUS ROG та Keychron Link. Для Bluetooth застосунок використовує власні джерела даних Windows. Точні моделі, USB-ID та позначки перевірки наведено в каталозі. [Каталог BatteryTray 2.4.2](https://github.com/qu1ncky/BatteryTray/blob/v2.4.2/docs/en/devices.md)
- HeadsetControl 4.3.0 слугує резервним джерелом для гарнітур Logitech, SteelSeries, Corsair, HyperX, Audeze, Sony та інших. Застосунок звертається до виявленого приймача з підтримуваною командою читання батареї, якщо точного показника ще немає. У каталозі шукайте позначку Windows і можливість читання заряду. [Каталог HeadsetControl 4.3.0](https://github.com/Sapd/HeadsetControl/blob/4.3.0/README.md#supported-devices)

PeripheralBattery отримує додаткові показники USB-пристроїв одноразовим опитуванням. Для пристроїв, які надсилають дані лише після зміни заряду, доступність відсотка може відрізнятися від BatteryTray. Якщо система бачить кілька однакових приймачів, а модуль повертає один результат на модель, застосунок пропускає неоднозначний збіг.

Фонове опитування через режим завантажувача вимкнено для приймача Logitech G435 `046D:0ACB`, оскільки воно перериває звук. Для Razer BlackShark V2 Pro PlayStation `1532:1014` також вимкнено фонове читання через HeadsetControl. Стандартні показники Windows використовуються за наявності.

## Стандартні способи підключення

| Підключення | Джерело |
| --- | --- |
| Bluetooth Classic | Дані Windows про підключений пристрій |
| Bluetooth LE | Дані Windows і стандартна служба батареї Bluetooth |
| USB і 2,4 ГГц | Дані Windows, стандартні поля HID або протокол відповідного приймача |
| Ігрові контролери | USB, Bluetooth і підтримувані звіти Windows Gaming Input |

Ліцензії та відомості про авторів містяться в `ThirdParty/BatteryTray` і `ThirdParty/HeadsetControl`. Вихідні коди HeadsetControl і його залежностей містяться в `ThirdParty/HeadsetControl/source`.
