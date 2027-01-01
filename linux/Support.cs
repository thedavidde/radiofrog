using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
namespace Radiofrog.Linux;
/// <summary>Gerätekennung (für die lokale Verschlüsselung der Einstellungen). Keine Aktivierung, kein Konto.</summary>
public static class Support
{
    // Die Ableitung bleibt unverändert, damit bereits verschlüsselte Einstellungen lesbar bleiben.
    public static string Device => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("Sendewerk|linux|" + File.ReadAllText("/etc/machine-id").Trim()))).ToLowerInvariant();
}
