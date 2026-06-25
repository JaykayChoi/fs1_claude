#if FS1_INCLUDE_LOCALBACKEND
using System;
using System.Security.Cryptography;

namespace FS1.Backend.Local
{
    // Derives the 32-byte SQLCipher page-encryption key for a Steam save database
    // from the user's SteamID. The encrypted DB is what backs the localbackend Steam
    // save layer (SQLite3 Multiple Ciphers / SQLCipher-compatible scheme).
    //
    // Why PBKDF2 and not "just use the SteamID bytes":
    //   A SteamID is only 64 bits and is fully predictable to anyone who knows
    //   the player. Feeding it raw into SQLCipher would make the key trivially
    //   guessable. PBKDF2 (Rfc2898DeriveBytes) stretches the low-entropy SteamID
    //   into a 256-bit key and adds a deterministic per-app salt, so the on-disk
    //   key is not the SteamID and a brute-force over the 64-bit SteamID space is
    //   slowed by the iteration count.
    //
    // Honest threat-model ceiling — read before "hardening" this further:
    //   The key is derived entirely from data available on the client (SteamID +
    //   a salt baked into the binary). A determined attacker who reverse-engineers
    //   the player binary can recover AppSalt and re-derive the key for their own
    //   SteamID. This is *casual-cheat deterrence* (stops a hex editor and a
    //   curious user poking at the .db with a generic SQLite browser), NOT an
    //   unbreakable secret. True tamper-proofing of single-player saves is not
    //   achievable on the client; do not pretend otherwise. Cheat defense only
    //   matters in the Steam/localbackend build anyway (see STEAMWORKS.md).
    //
    // Determinism requirement (do NOT make this hardware-derived):
    //   The same SteamID MUST always produce the same key on every machine, so a
    //   save synced via Steam Cloud to a second PC stays readable. That rules out
    //   any per-device entropy (MAC address, machine GUID, DPAPI, etc.). AppSalt
    //   is therefore a fixed compiled-in constant, not a generated value.
    public static class SaveKeyDerivation
    {
        // PBKDF2 iteration count. 100k is a deliberate middle ground: high enough
        // to add meaningful cost to a brute force over the SteamID space, low
        // enough that a single derivation at login stays well under a frame budget
        // when run off the main thread (callers invoke this via
        // UniTask.RunOnThreadPool so the login UI never stalls).
        private const int Iterations = 100_000;

        // Output key length in bytes. SQLite3 Multiple Ciphers / the byte[] key
        // path of com.gilzoide.sqlite-net requires EXACTLY 32 bytes (256-bit);
        // any other length throws ArgumentException when the connection opens.
        private const int KeyLengthBytes = 32;

        // Fixed application salt. This is intentionally a hardcoded constant and
        // NOT secret — its only job is to domain-separate FS1 save keys from any
        // other PBKDF2 use and to lengthen the derived material. It MUST remain
        // byte-for-byte stable forever: changing it would silently re-key every
        // existing save and make all prior databases unreadable. It must also stay
        // a compile-time constant (not hardware-derived) so Steam Cloud sync to a
        // second machine can re-derive the identical key. 16 bytes (128-bit) is
        // the minimum recommended salt size.
        private static readonly byte[] AppSalt =
        {
            0x46, 0x53, 0x31, 0x53, 0x61, 0x76, 0x65, 0x21,
            0x9C, 0x2D, 0xB7, 0x4E, 0x10, 0xA3, 0xF8, 0x6B,
        };

        // Derives the 32-byte SQLCipher key for the given SteamID.
        //
        // CPU-bound (PBKDF2 runs Iterations rounds of HMAC-SHA256); callers MUST
        // run this off the main thread (UniTask.RunOnThreadPool) so the login
        // moment does not hitch. Returns a fresh 32-byte array on every call.
        public static byte[] DeriveKey(ulong steamId)
        {
            // The SteamID is the low-entropy "password". BitConverter encodes it
            // as 8 little-endian bytes; endianness only needs to be consistent
            // with itself (same machine code path always), and it is.
            byte[] password = BitConverter.GetBytes(steamId);

            // Explicit SHA-256 PRF: the parameterless/legacy Rfc2898DeriveBytes
            // ctors default to SHA-1 on some runtimes, which we do not want. The
            // using-statement disposes the unmanaged HMAC state promptly.
            using (var pbkdf2 = new Rfc2898DeriveBytes(
                password,
                AppSalt,
                Iterations,
                HashAlgorithmName.SHA256))
            {
                return pbkdf2.GetBytes(KeyLengthBytes);
            }
        }
    }
}
#endif
