using FS1.Cms;
using FS1.Core.Base;
using UnityEditor;
using UnityEngine;

namespace FS1.Editor.Diagnostics
{
    // SecureInt/SecureLong/SecureFloat round-trip + equality verification.
    //
    // Subject under test: FS1.Core.Base.SecureNumeric. Runs against whatever branch the
    // current define state compiles (the editor defines FS1_INCLUDE_LOCALBACKEND, so this
    // exercises the real obfuscation path; the #else plain wrapper has an identical
    // surface by construction).
    //
    // Two traps this locks down for the whole localbackend build-out:
    //  - Lossy round-trip at edge values (long.MinValue/MaxValue). The Item load test
    //    only checks count + amount>0, so a lossy SecureLong would pass there but fail
    //    here — this is the real guard.
    //  - Equality on the MASKED field instead of the value. Two instances with the same
    //    value carry different random keys, so == must deobfuscate first.
    //  - The (I64Id)(long)secure double-cast every row->model->DTO mapper relies on
    //    (C# won't chain two user-defined implicit conversions).
    //
    // 실행: 유니티 메뉴 "FS1/Test/Run SecureNumeric Tests" 또는
    //   unity-cli exec "FS1.Editor.Diagnostics.RunSecureNumericTests.RunAllTests();"
    public static class RunSecureNumericTests
    {
        [MenuItem("FS1/Test/Run SecureNumeric Tests")]
        public static void RunAllTests()
        {
            Debug.Log("=== SecureNumeric 테스트 시작 ===");
            int passed = 0;
            int failed = 0;

            void Check(string label, bool condition)
            {
                if (condition)
                {
                    passed++;
                    Debug.Log($"✓ {label}");
                }
                else
                {
                    failed++;
                    Debug.LogError($"✗ {label}");
                }
            }

            // 1. SecureInt round-trip across edge values (XOR must be lossless).
            foreach (int v in new[] { int.MinValue, int.MaxValue, 0, 1, -1, 12345 })
            {
                Check($"SecureInt round-trip {v}", (int)(SecureInt)v == v);
            }

            // 2. SecureLong round-trip — the lossy-mask guard the Item test cannot catch.
            foreach (long v in new[] { long.MinValue, long.MaxValue, 0L, 1L, -1L, 9_000_000_000L })
            {
                Check($"SecureLong round-trip {v}", (long)(SecureLong)v == v);
            }

            // 3. SecureFloat round-trip (exact bit pattern, incl. extremes).
            foreach (float v in new[] { 0f, -1.5f, 3.14159f, float.MaxValue, float.MinValue })
            {
                Check($"SecureFloat round-trip {v}", (float)(SecureFloat)v == v);
            }

            // 3b. SecureFloat NaN / -0: operators are IEEE, Equals is Single-semantics.
            Check("SecureFloat NaN != NaN (operator)",
                !((SecureFloat)float.NaN == (SecureFloat)float.NaN));
            Check("SecureFloat NaN Equals NaN (Equals)",
                ((SecureFloat)float.NaN).Equals((SecureFloat)float.NaN));
            Check("SecureFloat -0f == +0f", (SecureFloat)(-0f) == (SecureFloat)0f);

            // 4. Wrapper-typed double-cast used by every mapper: (I64Id)(long)secure.
            SecureLong amount = (SecureLong)123L;
            I64Id id = (I64Id)(long)amount;
            Check("Wrapper double-cast (I64Id)(long)SecureLong", (long)id == 123L);

            // 5. Value-equality across different random keys.
            SecureInt a = (SecureInt)5;
            SecureInt b = (SecureInt)5;
            SecureInt c = (SecureInt)6;
            Check("SecureInt a == b (same value, different keys)", a == b);
            Check("SecureInt a.Equals(b)", a.Equals(b));
            Check("SecureInt GetHashCode(a) == GetHashCode(b)", a.GetHashCode() == b.GetHashCode());
            Check("SecureInt a != c", a != c);

            // 6. default(SecureX) deobfuscates to 0 (key == masked == 0).
            Check("default(SecureInt) == 0", (int)default(SecureInt) == 0);
            Check("default(SecureLong) == 0", (long)default(SecureLong) == 0L);
            Check("default(SecureFloat) == 0", (float)default(SecureFloat) == 0f);

            Debug.Log($"=== {passed} passed, {failed} failed ===");
        }
    }
}
