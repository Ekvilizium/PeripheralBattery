# Надсилання PeripheralBattery до Microsoft Store

Комплект призначений для публікації **PeripheralBattery 1.4.5** українською (`uk-UA`) для Windows 10 версії 1903 і новіших версій та Windows 11 (x64). До MSIX входять обидва допоміжні модулі для USB-приймачів. Microsoft Store підписує пакет під час публікації. [Вимоги до пакетів MSIX](https://learn.microsoft.com/en-us/windows/apps/publish/publish-your-app/msix/app-package-requirements)

## 1. Зареєструйте застосунок

Увійдіть у Microsoft Partner Center. Створіть продукт типу **MSIX or PWA app** і зарезервуйте назву **PeripheralBattery**. Відкрийте **Product management → Product identity** і скопіюйте значення трьох полів, зокрема префікс `CN=` у полі `Publisher`. [Microsoft Partner Center](https://partner.microsoft.com/dashboard/) · [Де знайти дані застосунку](https://learn.microsoft.com/en-us/windows/apps/publish/view-app-identity-details)

- `Package/Identity/Name`
- `Package/Identity/Publisher`
- `Package/Properties/PublisherDisplayName`

## 2. Зберіть пакет із вашими даними

Відкрийте Windows PowerShell у папці з розпакованим комплектом. Виконайте команди й введіть відповідні значення з Partner Center. Інструменти збирання беруться з підписаного пакета Microsoft SDK у NuGet. Якщо Windows SDK уже встановлено, можна пропустити першу команду й параметр `-MakeAppxPath`. [Довідка MakeAppx](https://learn.microsoft.com/en-us/windows/msix/package/create-app-package-with-makeappx-tool) · [Microsoft SDK BuildTools](https://www.nuget.org/packages/Microsoft.Windows.SDK.BuildTools/10.0.26100.9457)

```powershell
$makeAppx = powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Get-StoreTools.ps1
$name = Read-Host 'Package/Identity/Name'
$publisher = Read-Host 'Package/Identity/Publisher'
$publisherName = Read-Host 'Package/Properties/PublisherDisplayName'
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Build-StorePackage.ps1 `
    -IdentityName $name -Publisher $publisher -PublisherDisplayName $publisherName `
    -MakeAppxPath $makeAppx -OutputDirectory .\upload
```

Якщо ви зарезервували іншу назву, додайте `-DisplayName 'Назва вашого застосунку'`. Скрипт створить `upload\PeripheralBattery-Store-1.4.5-x64.msix` і локальний файл із контрольною сумою SHA‑256. Завантажте до розділу **Packages** пакет `PeripheralBattery-Store-1.4.5-x64.msix` зі своїми даними. Пакет із `Test` у назві призначений для локальної перевірки. [Завантаження пакета й перевірка даних застосунку](https://learn.microsoft.com/en-us/windows/apps/publish/fix-submission-failures)

## 3. Заповніть чернетку заявки

| Розділ Partner Center | Що вказати |
| --- | --- |
| Pricing and availability | Ціну й ринки, на яких буде доступний застосунок |
| Properties | Категорію **Utilities & tools**, загальнодоступну HTTPS-адресу політики конфіденційності й контакт служби підтримки |
| Age ratings | Відповіді на анкету IARC за наявними функціями. У застосунку немає облікових записів, реклами, вбудованих покупок і спілкування між користувачами |
| Packages | `upload\PeripheralBattery-Store-1.4.5-x64.msix` |
| Store listings | Українська (Україна), `uk-UA`. Текст із [LISTING.md](LISTING.md) і знімки екрана `01`–`03` у форматі PNG з папки `assets`. Для окремої плитки можна використати `store-icon-300.png` |
| Submission options | Розділи «Примітки для сертифікації» й «Обґрунтування `runFullTrust`» із [LISTING.md](LISTING.md) |

Перед заповненням **Properties** замініть `PUBLIC_SUPPORT_EMAIL` у [privacy.html](privacy.html) своєю контактною адресою та розмістіть сторінку за загальнодоступною HTTPS-адресою. Перевірте, чи відкривається вона в приватному вікні браузера без входу в обліковий запис. [Вимоги до політики конфіденційності](https://learn.microsoft.com/en-us/windows/apps/publish/store-readiness-checklist) · [Поля заявки в Partner Center](https://learn.microsoft.com/en-us/windows/apps/publish/publish-your-app/msix/create-app-submission)

## 4. Перевірте пакет

1. На тестовому комп’ютері з Windows перевірте запуск із меню «Пуск», показ заряду через USB і Bluetooth, налаштування та вихід. Перед перевіркою закрийте портативну версію, оскільки обидві версії використовують той самий механізм захисту від повторного запуску. Без підключених пристроїв перевірте порожній список, довідку та дію «Перевірити підключення».
2. Перевірте запуск разом із Windows, системне сповіщення про низький заряд і відкриття застосунку після натискання на сповіщення. Віджет з’являється, коли на панелі завдань є вільне місце.
3. Перевірте пакет на тестовому комп’ютері за допомогою Windows App Certification Kit зі складу Windows SDK. Після перевірки полів заявки натисніть **Submit for certification**. [Перевірка через WACK](https://learn.microsoft.com/en-us/windows/uwp/debug-test-perf/windows-app-certification-kit)

Щоб локально перевірити `PeripheralBattery-Test-1.4.5-x64.msix` у Windows 11, виконайте в PowerShell від імені адміністратора `Add-AppxPackage -Path .\PeripheralBattery-Test-1.4.5-x64.msix -AllowUnsigned`. Для локального встановлення у Windows 10 потрібен тестовий підпис. [Локальне встановлення MSIX](https://learn.microsoft.com/en-us/windows/msix/package/unsigned-package)
