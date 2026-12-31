using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

// Журнал помилок у теці налаштувань. Лишається на комп’ютері; останні рядки потрапляють у діагностичний звіт,
// який користувач переглядає перед копіюванням.
static class AppLog
{
    private const long MaxBytes = 256 * 1024;
    private static readonly object Gate = new object();
    private static readonly HashSet<string> Reported = new HashSet<string>();
    private static string file;

    public static string FilePath { get { return file; } }

    public static void Start(string folder)
    {
        lock (Gate) file = Path.Combine(folder, "log.txt");
    }

    public static void Write(string area, Exception error)
    {
        Write(area + ": " + error);
    }

    // Для помилок у циклах опитування: однакова помилка записується один раз за запуск.
    public static void WriteOnce(string area, Exception error)
    {
        lock (Gate)
            if (!Reported.Add(area + "|" + error.GetType().FullName + "|" + error.Message)) return;
        Write(area, error);
    }

    public static void Write(string message)
    {
        lock (Gate)
        {
            if (file == null) return;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                var info = new FileInfo(file);
                if (info.Exists && info.Length > MaxBytes)
                {
                    var previous = Path.ChangeExtension(file, ".old.txt");
                    File.Delete(previous);
                    File.Move(file, previous);
                }
                File.AppendAllText(file, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " " + message + Environment.NewLine, Encoding.UTF8);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    public static IList<string> Tail(int lines)
    {
        lock (Gate)
        {
            try
            {
                if (file == null || !File.Exists(file)) return new string[0];
                var all = File.ReadAllLines(file, Encoding.UTF8);
                return all.Skip(Math.Max(0, all.Length - lines)).ToList();
            }
            catch (IOException) { return new string[0]; }
            catch (UnauthorizedAccessException) { return new string[0]; }
        }
    }
}
