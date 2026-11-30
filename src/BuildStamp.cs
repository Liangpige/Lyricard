// Provenance marker. Everything here is compiled into the assembly: the serial lives in
// metadata (readable with strings/ILSpy) and the same marker is also spelled with zero-width
// characters, so a copy of this file carries the mark even if the visible text is rewritten.
//
// It is evidence, not protection: the source is public, so anyone can rebuild without it.

using System;
using System.Reflection;
using System.Text;

[assembly: AssemblyMetadata("Lyricard-Origin", "Liangpige/Lyricard")]
[assembly: AssemblyMetadata("Lyricard-Serial", "L0-6f2a9c1e")]

namespace Amc
{
    /// <summary>Build provenance: a readable serial plus an invisible copy of it.</summary>
    public static class BuildStamp
    {
        public const string Author = "Liangpige/Lyricard";
        public const string Serial = "L0-6f2a9c1e";

        // "lyricard", one byte per character; zero width non joiner = 1, zero width space = 0.
        public const string Invisible = "\u200B\u200C\u200C\u200B\u200C\u200C\u200B\u200B\u200B\u200C\u200C\u200C\u200C\u200B\u200B\u200C\u200B\u200C\u200C\u200C\u200B\u200B\u200C\u200B\u200B\u200C\u200C\u200B\u200C\u200B\u200B\u200C\u200B\u200C\u200C\u200B\u200B\u200B\u200C\u200C\u200B\u200C\u200C\u200B\u200B\u200B\u200B\u200C\u200B\u200C\u200C\u200C\u200B\u200B\u200C\u200B\u200B\u200C\u200C\u200B\u200B\u200C\u200B\u200B";

        /// <summary>Decodes <see cref="Invisible"/> back to text (used by --origin).</summary>
        public static string DecodeInvisible()
        {
            var sb = new StringBuilder();
            int value = 0;
            int bits = 0;
            for (int i = 0; i < Invisible.Length; i++)
            {
                value = (value << 1) | (Invisible[i] == '\u200C' ? 1 : 0);
                if (++bits == 8) { sb.Append((char)value); value = 0; bits = 0; }
            }
            return sb.ToString();
        }

        public static string Describe()
        {
            return "origin=" + Author + " serial=" + Serial + " hidden=" + DecodeInvisible();
        }
    }
}
