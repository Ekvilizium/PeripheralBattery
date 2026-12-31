# Підготовка випуску для Windows

## Збирання та перевірка

Змініть версію в `src/App/Program.cs` і `app.manifest`, допишіть `CHANGELOG.md` і запустіть `test.ps1`. Далі запустіть `package.ps1` у Windows із .NET Framework 4.8. Скрипт збирає застосунок, перевіряє хеші допоміжних модулів і звіряє файли всередині ZIP. За замовчуванням він створює `dist/PeripheralBattery-Windows.zip` і `dist/PeripheralBattery-Windows.sha256`.

```powershell
.\package.ps1
```

Для збирання з вихідного коду виконайте `build.ps1`. Команда `package.ps1 -WithoutBackends` створює архів `PeripheralBattery-Windows-Core.zip` із вбудованими профілями та джерелами даних Windows.

Для повного архіву покладіть `BatteryTray.exe` у `ThirdParty/BatteryTray`, а `headsetcontrol-windows-x86_64.exe` у `ThirdParty/HeadsetControl`. Скрипт перевірить їхні хеші. [BatteryTray 2.4.2](https://github.com/qu1ncky/BatteryTray/releases/download/v2.4.2/BatteryTray.exe) · [HeadsetControl 4.3.0](https://github.com/Sapd/HeadsetControl/releases/download/4.3.0/headsetcontrol-windows-x86_64.exe) · [Ліцензії та вихідний код](../THIRD-PARTY.md)

1. Розпакуйте архів у чисту папку й запустіть `PeripheralBattery.exe` від імені звичайного користувача. Перевірте перший запуск, віджет, налаштування, довідку та вихід. Сховайте вікно хрестиком і запустіть файл ще раз: вікно має відкритися. Перемкніть тему Windows: вікно має змінити кольори.
2. У Windows 10 і 11 перевірте підключення через Bluetooth і USB-приймач, стан без даних про заряд і зміну порога сповіщень. За можливості використайте також геймпад і бездротову гарнітуру.
3. Додайте ZIP і відповідний файл `.sha256` до випуску з номером зібраної версії. У репозиторії зберігайте вихідний код, скрипти й документацію.

## Публічний репозиторій

Перед відкриттям репозиторію власник визначає умови поширення застосунку. Для відкритого вихідного коду додайте вибрану ліцензію до кореня репозиторію. Перегляньте історію, файли випусків і долучені звіти перед зміною видимості. [Посібник із ліцензування на GitHub](https://docs.github.com/en/repositories/managing-your-repositorys-settings-and-features/customizing-your-repository/licensing-a-repository)
