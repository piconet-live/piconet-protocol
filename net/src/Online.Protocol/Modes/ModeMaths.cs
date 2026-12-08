// SPDX-License-Identifier: MPL-2.0
// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0. If a copy of the MPL was not
// distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.
namespace Online.Protocol;

/// <summary>The game's square root, bit for bit as the game computes it, for the mode language's <c>sqrt</c>: the
/// compiler folds constants with it, and every server and game must agree on its bits.</summary>
/// <remarks>The game's routine (main.dol 0x8006D0B4) starts from the processor's reciprocal square root estimate
/// (frsqrte), refines it twice (each step a single multiply whose multiplier the processor rounds to 25 bits, then a
/// single fused multiply-add rounded once), and multiplies by x; the result differs from IEEE sqrt in the last bits.
/// Written from the game program's own C (piconet-native: port/native/ppc/gekko_fp.h, its table gekko_fp_table.h,
/// and port/native/fzmode/src/operators.cpp's GameSqrt), which in turn was written from the processor's recorded
/// outputs, IBM's PowerPC 750CL User's Manual and IEEE 754. Runs in the host's default float mode (round to nearest,
/// denormals kept), as the game's mode interpreter does.</remarks>
public static class ModeMaths
{
    private const ulong Sign = 0x8000000000000000UL;
    private const ulong Exponent = 0x7FF0000000000000UL;
    private const ulong Fraction = 0x000FFFFFFFFFFFFFUL;
    private const ulong Quiet = 0x0008000000000000UL;

    /// <summary>frsqrte's data, one word a block of 2048 inputs (the block: the exponent's lowest bit and the top four
    /// fraction bits): the low 52 bits the block's first output fraction, the top 12 its step down in units of 2^26.
    /// The same words as gekko_fp_table.h (gekko_fp_table.py writes them from the processor's recorded outputs).
    /// </summary>
    private static readonly ulong[] FrsqrteBlocks =
    [
        0x56869FA000000000UL, 0x4F35F2E000000000UL, 0x48D554A000000000UL, 0x4354C30000000000UL,
        0x3E743C8000000000UL, 0x3A23BFC000000000UL, 0x36534B8000000000UL, 0x32E2DF0000000000UL,
        0x2FC2794000000000UL, 0x2D0219C000000000UL, 0x2A81BFC000000000UL, 0x28316AE000000000UL,
        0x26111A8000000000UL, 0x2430CE6000000000UL, 0x2260862000000000UL, 0x20B0416000000000UL,
        0x7A4FFE8000000000UL, 0x700F0A4000000000UL, 0x670E2A8000000000UL, 0x5F2D5C8000000000UL,
        0x584C9E4000000000UL, 0x524BEDC000000000UL, 0x4CCB498000000000UL, 0x47EAB00000000000UL,
        0x43AA204000000000UL, 0x3FA9994000000000UL, 0x3C291A0000000000UL, 0x38E8A1C000000000UL,
        0x35E8304000000000UL, 0x3327C48000000000UL, 0x30A75E4000000000UL, 0x2E66FD0000000000UL,
    ];

    /// <summary>The game's square root of <paramref name="x"/>: a NaN or +infinity is returned as it is; zero, a
    /// negative number or a denormal gives +0.</summary>
    public static float GameSqrt(float x)
    {
        if (float.IsNaN(x) || float.IsPositiveInfinity(x))
        {
            return x;
        }
        if (!(x > 0) || !float.IsNormal(x))
        {
            return 0;
        }
        var half = (float)(0.5 * x);
        var y = Frsqrte(x);
        for (var i = 0; i < 2; i++)
        {
            var square = (float)(y * Round25(y));
            var step = -(float)FmaSingle(square, Round25(half), -1.5);
            y = (float)(y * step);
        }
        return (float)(y * x);
    }

    private static ulong Bits(double d) => BitConverter.DoubleToUInt64Bits(d);

    private static double Double(ulong b) => BitConverter.UInt64BitsToDouble(b);

    /// <summary>frsqrte: the processor's estimate of 1/sqrt(x), the double in the register in, the double it leaves
    /// out. A positive normal x reads the exponent's lowest bit and the top 15 fraction bits (an index); the exponent
    /// is (3068 - E) / 2 rounded down for x's biased exponent E.</summary>
    internal static double Frsqrte(double x)
    {
        var b = Bits(x);
        if (unchecked(b - 0x0010000000000000UL) < 0x7FE0000000000000UL)
        {
            var i = (b >> 37) & 0xFFFF;
            var w = FrsqrteBlocks[(int)(i >> 11)];
            var frac = (w & Fraction) - (((w >> 52) * (i & 2047)) << 26);
            return Double(((3068 - (b >> 52)) >> 1) << 52 | frac);
        }
        var mag = b & ~Sign;
        if (mag < 0x0010000000000000UL)
        {
            return Double(b | Exponent);   // zero, denormal: its own bits with the exponent all ones
        }
        if (mag > Exponent)
        {
            return Double(b | Quiet);   // a NaN, quieted
        }
        return b == Exponent ? 0.0 : Double(Exponent | Quiet);   // +infinity: +0; a negative number: the default NaN
    }

    /// <summary>The multiplier of a single multiply as the processor uses it when the register holds a double: the bit
    /// pattern rounded to a multiple of 2^28, halves away from zero (an integer add, modulo 2^64). The identity on
    /// every single.</summary>
    internal static double Round25(double c) => Double(unchecked(Bits(c) + 0x0000000008000000UL) & ~0x000000000FFFFFFFUL);

    /// <summary>a * c + b as one fused operation rounded ONCE to single, returned as a double (the caller narrows it).
    /// The host's double fused multiply-add rounds the exact value once to a double r; narrowing r again differs from
    /// one rounding only when r lies exactly halfway between two singles and the exact value does not. Such a midpoint
    /// has its low 28 bits zero, so any other r is returned at once; otherwise r is stepped one place towards the exact
    /// value when it is not exact (rounding to odd, Boldo and Melquiond 2008), and the caller's narrowing gives the
    /// once-rounded result.</summary>
    internal static double FmaSingle(double a, double c, double b)
    {
        var r = Math.FusedMultiplyAdd(a, c, b);
        return (Bits(r) & 0x0FFFFFFFUL) != 0 ? r : FmaSingleSlow(a, c, b, r);
    }

    /// <summary>One of the three terms, floor(value / 2^low) modulo 2^128, negated when <paramref name="negative"/>;
    /// <paramref name="dropped"/> set when the floor dropped something.</summary>
    private static UInt128 Term(bool negative, UInt128 m, int e, int low, ref bool dropped)
    {
        if (m == UInt128.Zero)
        {
            return UInt128.Zero;
        }
        UInt128 q = UInt128.Zero;
        var rem = false;
        var k = e - low;
        if (k >= 0)
        {
            q = k < 128 ? m << k : UInt128.Zero;
        }
        else if (-k < 128)
        {
            q = m >> -k;
            rem = (m & ((UInt128.One << -k) - UInt128.One)) != UInt128.Zero;
        }
        else
        {
            rem = true;
        }
        dropped |= rem;
        return negative ? unchecked(UInt128.Zero - q - (rem ? UInt128.One : UInt128.Zero)) : q;
    }

    /// <summary>The double's value as m * 2^e (m below 2^53), m zero for a zero.</summary>
    private static ulong Split(double x, out int e)
    {
        var b = Bits(x);
        var biased = (int)((b >> 52) & 0x7FF);
        if (!(x != 0.0))
        {
            e = 0;
            return 0;
        }
        e = biased != 0 ? biased - 1075 : -1074;
        return biased != 0 ? (b & Fraction) | 0x0010000000000000UL : b & Fraction;
    }

    private static double FmaSingleSlow(double a, double c, double b, double r)
    {
        var rb = Bits(r);
        var mag = rb & ~Sign;
        // below 2^-152 every exact value rounds to a zero of r's sign; above 2^130 (infinities and NaNs too) the single
        // is an infinity or r's own; a normal single r is its own rounding
        if (mag < 0x3670000000000000UL || mag > 0x4810000000000000UL)
        {
            return r;
        }
        if (mag >= 0x3810000000000000UL && (rb & 0x1FFFFFFFUL) == 0)
        {
            return r;
        }
        var ma = Split(a, out var ea);
        var mc = Split(c, out var ec);
        var mb = Split(b, out var eb);
        var er = (int)(mag >> 52) - 1075;   // r is normal: r = (2^52 + fraction) * 2^er
        UInt128 mr = (rb & Fraction) | 0x0010000000000000UL;
        var productNegative = ((Bits(a) ^ Bits(c)) >> 63) != 0;
        var addendNegative = (Bits(b) >> 63) != 0;
        var rPositive = (rb >> 63) == 0;
        // d = a*c + b - r, |d| <= 2^(er-1) (r is the nearest double). In units of 2^low (low = er - 64 first) the three
        // terms' floors sum modulo 2^128 to h, and d / 2^low = h + f, f in [0, 2) the dropped parts (r drops none). h
        // is then within (-2^63 - 2, 2^63]: its sign is d's, except h == -1 with something dropped (d in [-1, 1)
        // units): then again 120 places lower; once low is below every term, nothing is dropped.
        var low = er - 64;
        int s;
        while (true)
        {
            var dropped = false;
            var h = unchecked(Term(productNegative, (UInt128)ma * mc, ea + ec, low, ref dropped)
                + Term(addendNegative, mb, eb, low, ref dropped) + Term(rPositive, mr, er, low, ref dropped));
            if ((h >> 127) == UInt128.Zero)
            {
                s = h != UInt128.Zero || dropped ? 1 : 0;
                break;
            }
            if (h != UInt128.MaxValue || !dropped)
            {
                s = -1;
                break;
            }
            low -= 120;
        }
        if (s == 0)
        {
            return r;
        }
        // one place towards the exact value: away from zero when d has r's sign
        return Double((s > 0) == rPositive ? rb + 1 : rb - 1);
    }
}
