using System;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Gannet.Core.Engine;

namespace Gannet.Core.Overrides;

// TASK 0.74 (R1/R7): stable identity keys. BT keys are infohash-keyed so a GID
// remap or re-add never loses overrides; HTTP keys hash the resource + dir so
// the schema is ready for F7 without migration.
public static class IdentityKeyBuilder
{
    public static string BuildBt(string infohash)
    {
        var normalized = TorrentInfoHash.Normalize(infohash)
            ?? throw new ArgumentException("invalid infohash", nameof(infohash));
        return "bt:" + normalized;
    }

    public static string BuildHttp(string scheme, string host, int port, string path, string dir)
    {
        var canonical = $"{scheme.ToLowerInvariant()}://{host.ToLowerInvariant()}:{port}{path}|{dir}";
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical))).ToLowerInvariant();
        return "http:" + hash;
    }

    // Fixed vector used by P-74-04: BuildHttp("http","Example.COM",80,
    // "/files/a.bin", @"C:\Downloads"). Changing this breaks 0.74 pinning.
    public const string HttpVectorKey = "http:7331abb1979a9ba6925aaa7a52ecb9f6c91081335ff4d149c697cf075828cdd8";
}
