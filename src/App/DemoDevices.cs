using System;
using System.Collections.Generic;
using System.Threading.Tasks;

// Вигадані пристрої для режиму --demo: знімки екрана й перевірка інтерфейсу без обладнання.
// Набір покриває всі стани картки: звичайний, низький заряд, заряджання, застаріле значення, немає даних.
sealed class DemoDevices
{
    private int scans;

    public Task<ScanResult> Scan()
    {
        scans++;
        var readings = new List<Reading>
        {
            new Reading("Робоча гарнітура", "USB · 2,4 ГГц", 68, "Рівень заряду отримано", DeviceKind.Headphones, "demo:headset"),
            new Reading("Миша для ігор", "USB · 2,4 ГГц", 12, "Рівень заряду отримано", DeviceKind.Mouse, "demo:mouse"),
            new Reading("Бездротова клавіатура", "Bluetooth", 87, "Заряджається", DeviceKind.Keyboard, "demo:keyboard", charging: true),
            // Після першого опитування геймпад «засинає», тож картка показує останнє відоме значення.
            new Reading("Геймпад", "Bluetooth", scans == 1 ? 52 : (int?)null, "Очікування оновлення", DeviceKind.Gamepad, "demo:gamepad"),
            new Reading("Запасна гарнітура", "USB · 2,4 ГГц", null, "Гарнітуру від’єднано від приймача", DeviceKind.Headphones, "demo:spare")
        };
        return Task.FromResult(new ScanResult(readings, false, false));
    }
}
