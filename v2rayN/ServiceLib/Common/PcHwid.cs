using System.Net.Http;

namespace ServiceLib.Common;

/// <summary>
/// Stable device id for the MozhnoVPN PC client (sent as x-hwid).
/// </summary>
public static class PcHwid
{
    private const string Prefix = "mozhnovpn-hwid-v1:";
    private static readonly Lock _lock = new();
    private static string? _cached;

    public static string Get()
    {
        if (_cached != null)
        {
            return _cached;
        }
        lock (_lock)
        {
            if (_cached != null)
            {
                return _cached;
            }

            var seed = string.Empty;
            try
            {
                var path = Utils.GetConfigPath("hwid.txt");
                if (File.Exists(path))
                {
                    seed = File.ReadAllText(path).Trim();
                }
                if (seed.Length < 32)
                {
                    seed = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N");
                    File.WriteAllText(path, seed);
                }
            }
            catch (Exception ex)
            {
                Logging.SaveLog("PcHwid", ex);
            }
            if (seed.Length < 32)
            {
                seed = Environment.MachineName + "-" + Environment.UserName;
            }

            var hash = SHA256.HashData(Encoding.UTF8.GetBytes(Prefix + seed));
            _cached = Convert.ToHexString(hash).ToLowerInvariant();
            return _cached;
        }
    }
}
