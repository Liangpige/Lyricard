// ---------------------------------------------------------------------------
// smoke.cs — runnable smoke tests for the shipped exe (no NuGet, no test runner).
//
// Loads bin\Lyricard.exe by reflection and checks the parts that are pure logic:
// LRC parsing/filtering, the multi-line window, the updater's swap, and the
// uninstall's "keep the user's lyrics" helper. Anything that needs a window,
// a player or the network stays out, so this runs on CI in a couple of seconds.
//
//   tools\smoke.exe            (defaults to bin\Lyricard.exe, relative to the repo root)
//   tools\smoke.exe <exe>      (point it at a deployed copy)
//
// Exit code 0 = all pass, 1 = a failure, 2 = the exe is missing.
// ---------------------------------------------------------------------------
using System;
using System.Collections;
using System.IO;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;

static class Smoke
{
    static Assembly asm;
    static int pass, fail;

    static void Main(string[] args)
    {
        string exe = args.Length > 0 ? args[0] : Path.Combine("bin", "Lyricard.exe");
        if (!File.Exists(exe))
        {
            Console.WriteLine("missing exe: " + exe);
            Environment.Exit(2);
        }
        // Load the bytes, not the path: the binder chokes on a non-ASCII path (the
        // workspace path contains non-ASCII characters), while File.ReadAllBytes does not care.
        asm = Assembly.Load(File.ReadAllBytes(exe));
        Console.WriteLine("loaded " + asm.GetName().Name + " from " + exe);

        Run("parse drops untimed lines", ParseDropsUntimed);
        Run("parse keeps the original of a same-stamp pair", ParseSameStampPair);
        Run("parse drops a translated block", ParseTranslationBlock);
        Run("parse keeps tagged and untagged extras and formats them", ParseLrcExtras);
        Run("sanitize cleans extras without changing the main lines", SanitizeLrcExtras);
        Run("placeholder lyrics become instrumental", PlaceholderIsInstrumental);
        Run("instrumental titles are recognised without swallowing namesakes", InstrumentalTitles);
        Run("an instrumental title skips lyrics lookup before cache and network", InstrumentalTitleSkipsLookup);
        Run("version parsing", VersionParsing);
        Run("multi-line window", MultiLineWindow);
        Run("traditional titles fold and get folded search keywords", ZhFoldAndQueries);
        Run("user data is preserved", UserDataPreserved);
        Run("user data keeps the layout template", UserDataKeepsLayout);
        Run("a locked user folder keeps data in place", UserDataPartialKeepsData);
        Run("config write survives a refused replace", ConfigWriteFallback);
        Run("updater swap", UpdaterSwap);
        Run("log redacts user paths", LogRedact);
        Run("log rotates at 5 MB", LogRotation);
        Run("cache cap prunes the oldest files", CacheCap);
        Run("playback clock snaps, slews and latches", PlaybackClockWalk);
        Run("config text parses and recovers from its backup", ConfigTextIo);
        Run("lyric outline setting persists", LyricOutlineSetting);
        Run("lyric cache keys, markers and pruning", LyricCacheIo);
        Run("source race prefers the calmer, simplified copy", SourceRaceBestOf);
        Run("apple lag stays scoped to Apple Music", AppleLagScoped);
        Run("apple fresh starts skip the first-report pin and replays restart at zero", AppleFreshAndReplay);
        Run("apple clock averages eight timeline publications and resets on jumps", AppleClockAverages);
        Run("seek detection needs a new number", SeekNeedsNewNumber);
        Run("stuck position is never resynced", StuckPositionNotResynced);
        Run("a bad seed is still resynced once the report settles", BadSeedStillResynced);
        Run("a new track starts from zero and only believes matching numbers", ZeroStartWindow);
        Run("netease 4.x is the laggy family", NetEase4IsLaggy);
        Run("update check finds the zip wherever it sits", UpdateCheckOrder);
        Run("update check keeps the asset API endpoint", UpdateCheckAssetApiUrl);
        Run("update download asks for zip bytes with a longer timeout", UpdateRequestSettings);
        Run("startup update check retries once after a failure", UpdateStartupRetries);
        Run("update failure labels distinguish download from check", UpdateFailureLabels);
        Run("update refuses a release without a digest", UpdateNeedsDigest);
        Run("update refuses a zip whose digest differs", UpdateBadDigest);
        Run("update installs a matching zip", UpdateGoodDigest);
        Run("beat mode fires on a transient, not on a steady tone", BeatMode);
        Run("match tiers follow the Lyricify thresholds", MatchTiers);
        Run("credit lines are recognised but a real lyric is not", CreditLines);
        Run("an exact title on the exact album passes a weak artist", AlbumBonus);
        Run("colour picker round-trips RGB and hex", ColorPickerMath);
        Run("lrclib search fallback picks the best scored hit", LrclibSearchFallback);
        Run("local lyric folder changes change its signature", LocalWatchSignature);
        Run("local import sanitizes name and matches a dashed title", LocalImportAndDash);
        Run("extra lyrics pick language, order and fall back", LyricExtraPick);
        Run("extra lyric row plan fills only the slots below the active line", LyricExtraPlan);
        Run("ttml extras attach translations and romanizations", TtmlExtras);
        Run("provider extras decode, attach and merge", LyricExtraProviders);
        Run("extra lyric config and cache marker persist", LyricExtraSetting);
        Run("single-line translation keeps two rows and centres the original", LyricSingleLayout);
        Run("long translations pan by their own width", LyricExtraScrollMath);
        Run("placeholder translations show the original when enabled", LyricPlaceholderOriginal);
        Run("same-text translations are kept and shown only when enabled", LyricSameText);
        Run("studio themes stay editor-only and persist by id", StudioThemeSetting);

        Console.WriteLine("PASS=" + pass + " FAIL=" + fail);
        Environment.Exit(fail == 0 ? 0 : 1);
    }

    static void LrclibSearchFallback()
    {
        Type ls = asm.GetType("Amc.LyricsService");
        MethodInfo pick = ls.GetMethod("PickLrclibSearch", BindingFlags.NonPublic | BindingFlags.Static);
        Expect(pick != null, "LyricsService.PickLrclibSearch is missing");
        Type dt = asm.GetType("Amc.LyricDoc");
        Expect(dt != null, "LyricDoc is not in the exe");

        string json = @"[{""id"":11,""trackName"":""Shape of You Tribute"",""artistName"":""Cover Band"",""albumName"":""Divide"",""duration"":233,""instrumental"":false,""syncedLyrics"":""[00:01.00]no
[00:02.00]no
[00:03.00]no""},{""id"":12,""trackName"":""Shape of You"",""artistName"":""Ed Sheeran"",""albumName"":""Divide"",""duration"":233,""instrumental"":false,""syncedLyrics"":""[00:20.00]The club isn't the best place
[00:24.00]So the bar is where I go
[00:28.00]Me and my friends at the table doing shots""},{""id"":13,""trackName"":""Shape of You"",""artistName"":""Wrong Artist"",""albumName"":""Divide"",""duration"":233,""instrumental"":false,""syncedLyrics"":""[00:01.00]wrong
[00:02.00]wrong
[00:03.00]wrong""}]";
        object doc = pick.Invoke(null, new object[] { json, "Shape of You", "Ed Sheeran", 233.0, "Divide" });
        Expect(doc != null, "search fallback did not pick a candidate");
        Expect(!(bool)dt.GetField("Instrumental").GetValue(doc), "a real lyric must not be marked instrumental");
        var lines = (System.Collections.ICollection)dt.GetField("Lines").GetValue(doc);
        Expect(lines != null && lines.Count == 3, "expected 3 lines from the best hit, got " + (lines == null ? -1 : lines.Count));
        string matched = (string)dt.GetField("Matched").GetValue(doc);
        Expect(matched == "Shape of You - Ed Sheeran", "picked wrong candidate: " + matched);

        string instrumental = @"[{""id"":14,""trackName"":""Shape of You"",""artistName"":""Ed Sheeran"",""albumName"":""Divide"",""duration"":233,""instrumental"":true,""syncedLyrics"":"""",""plainLyrics"":""""}]";
        object ins = pick.Invoke(null, new object[] { instrumental, "Shape of You", "Ed Sheeran", 233.0, "Divide" });
        Expect(ins != null && (bool)dt.GetField("Instrumental").GetValue(ins), "instrumental-only search hit was not accepted");
    }


    static void AppleClockAverages()
    {
        Type t = asm.GetType("Amc.AppleMusicClock");
        Expect(t != null, "AppleMusicClock is missing");
        object c = Activator.CreateInstance(t);
        MethodInfo obs = t.GetMethod("Observe");
        Expect(obs != null, "AppleMusicClock.Observe is missing");
        object[] a = new object[] { "apple|track", true, 0.0, 1L, 1000L, false };
        double v = (double)obs.Invoke(c, a);
        Expect(Math.Abs(v) < 0.001, "first sample should be 0, got " + v);
        Expect(a[5] != null && (bool)a[5], "first sample should reset");
        a = new object[] { "apple|track", true, 0.0, 1L, 1500L, false };
        v = (double)obs.Invoke(c, a);
        Expect(Math.Abs(v - 0.5) < 0.01, "same token should extrapolate to 0.5, got " + v);
        a = new object[] { "apple|track", true, 4.0, 2L, 5000L, false };
        v = (double)obs.Invoke(c, a);
        Expect(Math.Abs(v - 4.0) < 0.01, "second sample should stay at 4.0, got " + v);
        a = new object[] { "apple|track", true, 9.5, 3L, 10000L, false };
        v = (double)obs.Invoke(c, a);
        Expect(Math.Abs(v - 9.16667) < 0.05, "averaged sample should be 9.1667, got " + v);
        a = new object[] { "apple|track", true, 5.0, 4L, 11000L, false };
        v = (double)obs.Invoke(c, a);
        Expect(a[5] != null && (bool)a[5], "a 5 s jump should reset");
        Expect(Math.Abs(v - 5.0) < 0.01, "jump should start at 5.0, got " + v);
        for (int i = 0; i < 10; i++)
        {
            a = new object[] { "apple|track", true, 5.2 + i * 0.1, 10L + i, 12000L + i * 1000L, false };
            obs.Invoke(c, a);
        }
        int n = (int)t.GetProperty("SampleCount").GetValue(c, null);
        Expect(n <= 8, "sample cap should keep at most 8, got " + n);
    }
    static void LocalWatchSignature()
    {
        Type svc = asm.GetType("Amc.LyricsService");
        MethodInfo sig = svc.GetMethod("LocalSignatureOf", BindingFlags.NonPublic | BindingFlags.Static);
        Expect(sig != null, "LyricsService.LocalSignatureOf is missing");
        string dir = Temp("localwatch");
        try
        {
            string s0 = (string)sig.Invoke(null, new object[] { dir });
            string f = Path.Combine(dir, "Hello - World.lrc");
            File.WriteAllText(f, "[00:01.00]one\n[00:02.00]two\n[00:03.00]three\n", new UTF8Encoding(false));
            string s1 = (string)sig.Invoke(null, new object[] { dir });
            Expect(s1 != s0, "signature did not change when a local lyric appeared");
            File.WriteAllText(f, "[00:01.00]one\n[00:02.00]two\n[00:03.00]three\n[00:04.00]four\n", new UTF8Encoding(false));
            string s2 = (string)sig.Invoke(null, new object[] { dir });
            Expect(s2 != s1, "signature did not change when a local lyric was edited");
            File.Delete(f);
            string s3 = (string)sig.Invoke(null, new object[] { dir });
            Expect(s3 == s0, "signature did not return to its original value after removing the lyric");
        }
        finally { TryDelete(dir); }
    }

    // ---------- tests ----------

    /// <summary>
    /// The race must not be won by the loudest sheet: a copy that crams lines together (verse
    /// pasted in / translation merged on the same stamps) is penalised, and a Traditional copy
    /// loses to an equally scored Simplified one. This is selection logic only - no network.
    /// </summary>
    static void SourceRaceBestOf()
    {
        object calm = Parse("[00:01.00]alpha\r\n[00:04.00]beta\r\n[00:07.00]gamma\r\n", "unit");
        object burst = Parse("[00:01.00]a\r\n[00:01.40]b\r\n[00:01.80]c\r\n[00:02.20]d\r\n[00:02.60]e\r\n[00:03.00]f\r\n[00:03.40]g\r\n[00:03.80]h\r\n", "unit");
        object trad = Parse("[00:01.00]\u6211\u5011\r\n[00:04.00]\u9019\u6a23\r\n[00:07.00]\u8aac\u8a71\r\n", "unit");

        Type resT = asm.GetType("Amc.LyricResolver");
        Type srcT = asm.GetType("Amc.SrcResult");
        var list = (System.Collections.IList)Activator.CreateInstance(
            typeof(System.Collections.Generic.List<>).MakeGenericType(srcT));

        Func<object, double, object> add = delegate(object doc, double score)
        {
            object r = Activator.CreateInstance(srcT);
            srcT.GetField("Score").SetValue(r, score);
            srcT.GetField("Doc").SetValue(r, doc);
            list.Add(r);
            return r;
        };

        object calmRes = add(calm, 0.90);
        object burstRes = add(burst, 0.90);
        object tradRes = add(trad, 0.90);
        object emptyRes = add(null, 0.99);

        object best = resT.GetMethod("BestOf").Invoke(null, new object[] { list });
        Expect(ReferenceEquals(best, calmRes),
            "calm copy should win over a bursty one at the same score");
        Expect(!ReferenceEquals(best, tradRes), "traditional copy must lose at the same score");
        Expect(!ReferenceEquals(best, emptyRes), "a source without a document must be ignored");

        // Removing the calm copy leaves the traditional one: it still beats the bursty sheet.
        list.Remove(calmRes);
        object best2 = resT.GetMethod("BestOf").Invoke(null, new object[] { list });
        Expect(ReferenceEquals(best2, tradRes), "traditional copy should beat the bursty one");
    }

    static void ParseDropsUntimed()
    {
        string lrc =
            "[00:01.00]first line\r\n" +
            "[00:03.50]second line\r\n" +
            "[00:06.00]third line\r\n" +
            "[00:09.00]fourth line\r\n" +
            "plain text without a stamp\r\n";
        object doc = Parse(lrc, "unit");
        int n = (int)Lines(doc).Count;
        Expect(n == 4, "expected 4 timed lines, got " + n);
        Expect(Line(doc, 0) == "first line", "first line was '" + Line(doc, 0) + "'");
        Expect(Line(doc, 3) == "fourth line", "last line was '" + Line(doc, 3) + "'");
    }

    static void ParseSameStampPair()
    {
        string lrc =
            "[00:01.00]ワタシを見ています\r\n" +
            "[00:01.00]注视着你\r\n" +
            "[00:03.00]ワタシが\r\n" +
            "[00:03.00]着你\r\n";
        object doc = Parse(lrc, "unit", "テスト", "テスト歌手");
        int n = (int)Lines(doc).Count;
        Expect(n == 2, "expected the translation rows to collapse, got " + n);
        Expect(Line(doc, 0) == "ワタシを見ています", "kept '" + Line(doc, 0) + "' instead of the original");
    }

    static void ParseTranslationBlock()
    {
        string lrc =
            "[00:01.00]hello\r\n" +
            "[00:02.00]world\r\n" +
            "[00:01.00]你好\r\n" +
            "[00:02.00]世界\r\n";
        object doc = Parse(lrc, "unit", "hello", "unit artist");
        int n = (int)Lines(doc).Count;
        Expect(n == 2, "expected one block, got " + n + " lines");
        Expect(Line(doc, 0) == "hello" && Line(doc, 1) == "world", "kept the translated block");
    }

    static void ParseLrcExtras()
    {
        string lrc =
            "#src=unit\r\n" +
            "#extra=1\r\n" +
            "[00:01.00]hello\r\n" +
            "[00:01.00][>zh-Hans]你好\r\n" +
            "[00:01.00][<ja-Latn]haro\r\n" +
            "[00:01.00]你好\r\n" +
            "[00:03.00]world\r\n" +
            "[00:03.00]世界\r\n" +
            "[00:03.00][>zh-Hans]world\r\n" +
            "[00:03.00][<ja-Latn]world\r\n" +
            "无时间戳译文\r\n";
        object doc = Parse(lrc, "unit", "hello", "unit artist");
        Expect((bool)Field(doc, "ExtraChecked"), "#extra=1 was not read");
        Expect((int)Field(doc, "ExtraFormat") == 1, "#extra=1 format was not read");
        IList lines = Lines(doc);
        Expect(lines.Count == 2, "expected 2 sung lines, got " + lines.Count);
        IList e0 = ExtrasAt(doc, 0);
        IList e1 = ExtrasAt(doc, 1);
        Expect(e0 != null && e0.Count == 3, "line 0 extras were " + (e0 == null ? 0 : e0.Count));
        Expect(Field(e0[0], "Kind").ToString() == "Translation" && (string)Field(e0[0], "Lang") == "zh-Hans" &&
            (string)Field(e0[0], "Text") == "你好", "translation tag was not preserved");
        Expect(Field(e0[1], "Kind").ToString() == "Romanization" && (string)Field(e0[1], "Lang") == "ja-Latn" &&
            (string)Field(e0[1], "Text") == "haro", "romanization tag was not preserved");
        Expect(Field(e0[2], "Kind").ToString() == "Translation" && (string)Field(e0[2], "Lang") == "" &&
            (string)Field(e0[2], "Text") == "你好", "untagged same-stamp translation was not preserved");
        Expect(e1 != null && e1.Count == 3, "line 1 extras were " + (e1 == null ? 0 : e1.Count));
        Expect((string)Field(e1[0], "Text") == "世界" && (string)Field(e1[1], "Text") == "world" &&
            (string)Field(e1[2], "Text") == "无时间戳译文",
            "same-stamp/untimed extras were not attached or the same-text translation was dropped");
        Expect(Field(e1[1], "Kind").ToString() == "Translation" &&
            (string)Field(e1[1], "Lang") == "zh-Hans", "same-text translation was not kept as a translation");

        object pure = Parse("just plain text\r\nsecond line\r\n", "unit");
        Expect(Lines(pure).Count == 0, "a pure untimed file must stay empty");

        Type svc = asm.GetType("Amc.LyricsService");
        MethodInfo fmt = svc.GetMethod("FormatLrc", BindingFlags.NonPublic | BindingFlags.Static);
        Expect(fmt != null, "FormatLrc is missing");
        string text = (string)fmt.Invoke(null, new object[] { doc });
        Expect(text.Contains("#extra=3"), "cache format did not record #extra=3");
        Expect(text.Contains("[00:01.00][>zh-Hans]你好") && text.Contains("[00:01.00][<ja-Latn]haro"),
            "cache format lost an extra row");
        object back = Parse(text, "unit", "hello", "unit artist");
        Expect(Lines(back).Count == 2, "round trip changed the sung line count");
        Expect((int)Field(back, "ExtraFormat") == 3, "round trip did not record #extra=3");
        IList e0b = ExtrasAt(back, 0);
        IList e1b = ExtrasAt(back, 1);
        Expect(e0b != null && e0b.Count == 3 && e1b != null && e1b.Count == 3,
            "round trip changed the extras");
        Expect(Field(e0b[0], "Kind").ToString() == "Translation" && (string)Field(e0b[0], "Lang") == "zh-Hans" &&
            (string)Field(e0b[0], "Text") == "你好", "round trip lost a translation");
        Expect((string)Field(e1b[1], "Text") == "world" &&
            (string)Field(e1b[2], "Text") == "无时间戳译文", "round trip lost a same-text or untimed extra");
    }

    static void SanitizeLrcExtras()
    {
        string lrc =
            "[00:01.00]hello\r\n" +
            "[00:01.00][>zh]你好\r\n" +
            "[00:01.00][>zh]作词：某人\r\n" +
            "[00:01.00][>zh]。。。\r\n" +
            "[00:01.00][<ja-Latn]??\r\n" +
            "[00:01.00][>zh]hello\r\n" +
            "[00:01.00][<ja-Latn]hello\r\n" +
            "[00:03.00]world\r\n" +
            "[00:03.00][>zh]世界\r\n";
        object doc = Parse(lrc, "unit", "hello", "unit artist");
        Type svc = asm.GetType("Amc.LyricsService");
        MethodInfo sanitize = svc.GetMethod("Sanitize", BindingFlags.NonPublic | BindingFlags.Static);
        Expect(sanitize != null, "Sanitize is missing");
        object clean = sanitize.Invoke(null, new object[] { doc, "hello", "unit artist", 5.0 });
        Expect(Lines(clean).Count == 2, "sanitize changed the sung line count");
        IList e0 = ExtrasAt(clean, 0);
        IList e1 = ExtrasAt(clean, 1);
        Expect(e0 != null && e0.Count == 3 && (string)Field(e0[0], "Text") == "你好" &&
            (string)Field(e0[1], "Text") == "。。。" && (string)Field(e0[2], "Text") == "hello",
            "sanitize kept a credit/duplicate or dropped a placeholder/same-text translation");
        Expect(e1 != null && e1.Count == 1 && (string)Field(e1[0], "Text") == "世界",
            "sanitize dropped a real extra");
    }

    static void PlaceholderIsInstrumental()
    {
        object doc = Parse("[00:01.00]纯音乐，请欣赏\r\n", "unit", "x", "y");
        Type t = asm.GetType("Amc.LyricsService");
        MethodInfo sanitize = t.GetMethod("Sanitize", BindingFlags.NonPublic | BindingFlags.Static);
        Expect(sanitize != null, "Sanitize not found");
        object clean = sanitize.Invoke(null, new object[] { doc, "x", "y", 100.0 });
        bool instr = (bool)Field(clean, "Instrumental");
        Expect(instr, "placeholder-only lyrics were not marked instrumental");
    }

    static void InstrumentalTitles()
    {
        Type svc = asm.GetType("Amc.LyricsService");
        MethodInfo titleCheck = svc.GetMethod("TitleIsInstrumental",
            BindingFlags.NonPublic | BindingFlags.Static);
        Expect(titleCheck != null, "LyricsService.TitleIsInstrumental is missing");
        string[] yes =
        {
            "December Will Shine (Instrumental)",
            "Song [Instrumental Version]",
            "Song (Off Vocal)",
            "Song（Off-Vocal）",
            "Song (Karaoke)",
            "Song (Inst.)",
            "Song【伴奏】",
            "一首纯音乐",
            "純音樂 · 請欣賞",
            "Song (Instrumental Live)"
        };
        foreach (string title in yes)
            Expect((bool)titleCheck.Invoke(null, new object[] { title }),
                "instrumental title was not recognised: " + title);
        string[] no =
        {
            null,
            "",
            "Hello",
            "Adele",
            "Instrumental",
            "The Instrumentalist",
            "Karaoke Night",
            "Love (Live)",
            "December Will Shine"
        };
        foreach (string title in no)
            Expect(!(bool)titleCheck.Invoke(null, new object[] { title }),
                "a normal song title was mistaken for an instrumental: " + title);
    }

    static void InstrumentalTitleSkipsLookup()
    {
        Type svc = asm.GetType("Amc.LyricsService");
        MethodInfo get = svc.GetMethod("Get");
        Expect(get != null, "LyricsService.Get is missing");
        string title = "December Will Shine (Instrumental)";
        object service = Activator.CreateInstance(svc);
        // Deliberately ask for a forced lookup too: the title is a declaration, not a cache hint.
        object doc = get.Invoke(service, new object[] { title, "塞壬唱片-MSR", 225.0, true, "" });
        Expect(doc != null, "instrumental title returned no document");
        Expect((bool)Field(doc, "Instrumental"), "instrumental title was not marked instrumental");
        Expect(Lines(doc).Count == 0, "instrumental title must not invent lyric lines");
        Expect((string)Field(doc, "Source") == "title", "instrumental title should be answered by its title");
        Expect((string)Field(doc, "Matched") == title, "instrumental title did not keep the original title");
    }

    static void VersionParsing()
    {
        Type t = asm.GetType("Amc.Updater");
        MethodInfo parse = t.GetMethod("ParseVersion", BindingFlags.Public | BindingFlags.Static);
        Expect(parse.Invoke(null, new object[] { "v0.5.9" }).ToString() == "0.5.9", "v0.5.9");
        Expect(parse.Invoke(null, new object[] { "v0.5.9-beta" }).ToString() == "0.5.9", "v0.5.9-beta");
        Expect(parse.Invoke(null, new object[] { "" }).ToString() == "0.0.0", "empty version");
    }

    static void MultiLineWindow()
    {
        Type t = asm.GetType("Amc.LyricWindow");
        MethodInfo window = t.GetMethod("Window");
        string[] atStart = (string[])window.Invoke(null, new object[] { new[] { "a", "b", "c", "d", "e" }, 0, 3, 2 });
        Expect(atStart.Length == 3, "expected 3 rows, got " + atStart.Length);
        Expect(atStart[0] == "", "row before the first line should stay blank, got '" + atStart[0] + "'");
        Expect(atStart[1] == "a", "the first line should sit on the active row, got '" + atStart[1] + "'");
        Expect(atStart[2] == "b", "the next row should be 'b', got '" + atStart[2] + "'");

        string[] middle = (string[])window.Invoke(null, new object[] { new[] { "a", "b", "c", "d", "e" }, 2, 3, 3 });
        Expect(middle[2] == "c" && middle[1] == "b" && middle[0] == "a", "active-row 3 should end with 'c'");
    }

    /// <summary>
    /// Traditional and Simplified spellings of the same song must fold to one string before
    /// scoring (周杰倫 vs 周杰伦 used to score 0 and be thrown away), and the search ladder must
    /// offer the folded keywords as well - otherwise a Hong Kong release never finds lyrics
    /// whose catalogue entry is Simplified.
    /// </summary>
    static void ZhFoldAndQueries()
    {
        Type zh = asm.GetType("Amc.ZhScript");
        Expect(zh != null, "Amc.ZhScript is missing");
        MethodInfo fold = zh.GetMethod("Fold", BindingFlags.Public | BindingFlags.Static);
        Expect(fold != null, "ZhScript.Fold is missing");

        Expect((string)fold.Invoke(null, new object[] { "周杰倫" }) == "周杰伦", "周杰倫 should fold to 周杰伦");
        // StrConv (the optional VB converter) misses this one; the built-in table has to cover it.
        Expect((string)fold.Invoke(null, new object[] { "後來" }) == "后来", "後來 should fold to 后来");
        Expect((string)fold.Invoke(null, new object[] { "周杰伦" }) == "周杰伦", "simplified input must stay put");
        Expect((string)fold.Invoke(null, new object[] { "Shape of You" }) == "Shape of You", "ASCII must survive untouched");
        Expect((string)fold.Invoke(null, new object[] { "" }) == "", "empty stays empty");
        Expect((string)fold.Invoke(null, new object[] { "쏘리 쏘리" }) == "쏘리 쏘리",
            "Hangul must survive folding (VB StrConv turns it into '?')");
        Expect((string)fold.Invoke(null, new object[] { "Γειά" }) == "Γειά",
            "accented Greek must survive folding");

        Type tu = asm.GetType("Amc.TextUtil");
        MethodInfo clean = tu.GetMethod("Clean", BindingFlags.Public | BindingFlags.Static);
        Expect(clean != null, "TextUtil.Clean is missing");
        Expect((string)clean.Invoke(null, new object[] { "쏘리 쏘리" }) == "쏘리 쏘리",
            "a Korean-only title must not clean to an empty string");
        Expect((string)clean.Invoke(null, new object[] { "봄 (feat. 박고운) (Ballad ver.)" }) == "봄 feat 박고운 ballad ver",
            "a Korean title with Latin decoration should keep both parts");
        MethodInfo queries = tu.GetMethod("SearchQueries", BindingFlags.Public | BindingFlags.Static);
        Expect(queries != null, "TextUtil.SearchQueries is missing");

        string[] zhTiers = (string[])queries.Invoke(null, new object[] { "周杰倫 (Live)", "陳奕迅" });
        Expect(zhTiers.Length >= 3, "a Traditional title should produce at least three tiers, got " + zhTiers.Length);
        Expect(zhTiers[0].IndexOf("周杰倫") >= 0, "tier 1 should keep the reported spelling, got '" + zhTiers[0] + "'");
        bool hasFolded = false;
        foreach (string q in zhTiers) if (q.IndexOf("周杰伦") >= 0) hasFolded = true;
        Expect(hasFolded, "no tier carries the folded title: " + string.Join(" | ", zhTiers));

        string[] ascii = (string[])queries.Invoke(null, new object[] { "Shape of You", "Ed Sheeran" });
        Expect(ascii.Length == 2, "an ASCII title needs no folded duplicate, got " + ascii.Length);
        Expect(ascii[0] == "Shape of You Ed Sheeran", "tier 1 should be 'title artist', got '" + ascii[0] + "'");
        Expect(ascii[1] == "Shape of You", "tier 2 should be the bare title, got '" + ascii[1] + "'");

        // " - Remastered 2011" and "(feat. X)" must be gone before they become keywords.
        string[] decorated = (string[])queries.Invoke(null, new object[] { "Hello (feat. Someone)", "Adele" });
        Expect(decorated[0].IndexOf("feat") < 0, "feat. survived into the query: '" + decorated[0] + "'");
    }

    static void UserDataPreserved()
    {
        string root = Temp("smoke-ud");
        string data = Path.Combine(root, "data");
        string exeDir = Path.Combine(root, "app");
        Directory.CreateDirectory(Path.Combine(data, "lrc"));
        Directory.CreateDirectory(exeDir);
        File.WriteAllText(Path.Combine(data, "lrc", "mine.lrc"), "[00:01.00]x\r\n");

        Type t = asm.GetType("Amc.UserData");
        bool has = (bool)t.GetMethod("HasUserFiles").Invoke(null, new object[] { data });
        Expect(has, "HasUserFiles said no");

        string backup = (string)t.GetMethod("Preserve").Invoke(null, new object[] { data, exeDir });
        Expect(!string.IsNullOrEmpty(backup), "Preserve returned nothing");
        Expect(backup != null && backup.Contains("Lyricard-Backup-"), "backup path was '" + backup + "'");
        Expect(backup != null && File.Exists(Path.Combine(backup, "lrc", "mine.lrc")), "lyrics missing from the backup");
        Expect(!Directory.Exists(Path.Combine(data, "lrc")), "the source lrc folder was not moved");
        TryDelete(root);
    }

    /// <summary>
    /// layout.ini is the editable template the README promises; uninstall must rescue it with
    /// the lyrics, not leave it for the data\ wipe.
    /// </summary>
    static void UserDataKeepsLayout()
    {
        string root = Temp("smoke-udl");
        string data = Path.Combine(root, "data");
        string exeDir = Path.Combine(root, "app");
        Directory.CreateDirectory(Path.Combine(data, "lrc"));
        Directory.CreateDirectory(exeDir);
        File.WriteAllText(Path.Combine(data, "lrc", "mine.lrc"), "[00:01.00]x\r\n");
        File.WriteAllText(Path.Combine(data, "layout.ini"), "[Title]\r\nX=1\r\n");

        Type t = asm.GetType("Amc.UserData");
        string backup = (string)t.GetMethod("Preserve").Invoke(null, new object[] { data, exeDir });
        Expect(!string.IsNullOrEmpty(backup), "Preserve returned nothing");
        Expect(backup != null && File.Exists(Path.Combine(backup, "layout.ini")), "the layout template is missing from the backup");
        Expect(!File.Exists(Path.Combine(data, "layout.ini")), "the template stayed in data");
        Expect(!Directory.Exists(Path.Combine(data, "lrc")), "lyrics stayed in data");
        TryDelete(root);
    }

    /// <summary>
    /// One folder refusing to move must not let the caller delete data\: the leftover export
    /// folder would go with it. Preserve has to report failure instead.
    /// </summary>
    static void UserDataPartialKeepsData()
    {
        string root = Temp("smoke-udp");
        string data = Path.Combine(root, "data");
        string exeDir = Path.Combine(root, "app");
        Directory.CreateDirectory(Path.Combine(data, "lrc"));
        Directory.CreateDirectory(Path.Combine(data, "lrc-export"));
        Directory.CreateDirectory(exeDir);
        File.WriteAllText(Path.Combine(data, "lrc", "mine.lrc"), "x");
        File.WriteAllText(Path.Combine(data, "lrc-export", "share.lrc"), "y");

        Type t = asm.GetType("Amc.UserData");
        FieldInfo hook = t.GetField("TestRefuseMove", BindingFlags.NonPublic | BindingFlags.Static);
        hook.SetValue(null, "lrc-export");
        try
        {
            string backup = (string)t.GetMethod("Preserve").Invoke(null, new object[] { data, exeDir });
            Expect(backup == null, "a partial move reported success");
            Expect(Directory.Exists(Path.Combine(data, "lrc-export")), "the folder that refused to move was thrown away");
            bool has = (bool)t.GetMethod("HasUserFiles").Invoke(null, new object[] { data });
            Expect(has, "HasUserFiles said the leftovers are gone");
        }
        finally { hook.SetValue(null, null); }
        TryDelete(root);
    }

    /// <summary>
    /// File.Replace is refused on some machines (volume, scanner, controlled folder access).
    /// The fallback then used to delete the main file without ever writing .bak, so a second
    /// failure lost the config. Both refusal paths are simulated here.
    /// </summary>
    static void ConfigWriteFallback()
    {
        string dir = Temp("cfg-fallback");
        string path = Path.Combine(dir, "config.ini");
        Type t = asm.GetType("Amc.ConfigStore");
        MethodInfo write = t.GetMethod("WriteAtomic", BindingFlags.Public | BindingFlags.Static);
        FieldInfo noReplace = t.GetField("TestRefuseReplace", BindingFlags.NonPublic | BindingFlags.Static);
        FieldInfo noMove = t.GetField("TestRefuseMove", BindingFlags.NonPublic | BindingFlags.Static);
        FieldInfo noLast = t.GetField("TestFailLastMove", BindingFlags.NonPublic | BindingFlags.Static);
        try
        {
            write.Invoke(null, new object[] { path, "Scale=0.5\r\nA=1\r\n" });
            write.Invoke(null, new object[] { path, "Scale=0.6\r\nA=2\r\n" });

            noReplace.SetValue(null, true);
            noMove.SetValue(null, true);
            write.Invoke(null, new object[] { path, "Scale=0.7\r\nA=3\r\n" });
            Expect(File.Exists(path + ".bak"), "no .bak after a refused replace");
            Expect(File.ReadAllLines(path + ".bak")[0] == "Scale=0.6", ".bak does not hold the previous generation");
            Expect(File.ReadAllLines(path)[0] == "Scale=0.7", "the new write did not land");

            noLast.SetValue(null, true);
            bool threw = false;
            try { write.Invoke(null, new object[] { path, "Scale=0.8\r\nA=4\r\n" }); }
            catch (TargetInvocationException) { threw = true; }
            Expect(threw, "the last-resort failure was swallowed");
            object[] ra = new object[] { path, false };
            string[] lines = (string[])t.GetMethod("ReadConfig").Invoke(null, ra);
            Expect(lines.Length > 0 && lines[0] == "Scale=0.7", "recovery from .bak failed: " + string.Join("|", lines));
        }
        finally
        {
            noReplace.SetValue(null, false);
            noMove.SetValue(null, false);
            noLast.SetValue(null, false);
            TryDelete(dir);
        }
    }

    static void UpdaterSwap()
    {
        string root = Temp("smoke-swap");
        string self = Path.Combine(root, "Lyricard.exe");
        string fresh = Path.Combine(root, "download.exe");
        Write(self, 200000, 10);
        Write(fresh, 240000, 90);
        string want = Sha(fresh);

        Type t = asm.GetType("Amc.Updater");
        MethodInfo swap = t.GetMethod("SwapExe", BindingFlags.Public | BindingFlags.Static);
        Expect(swap != null, "SwapExe not found");

        object[] args = new object[] { self, fresh, null };
        bool ok = (bool)swap.Invoke(null, args);
        Expect(ok, "swap failed: " + args[2]);
        Expect(Sha(self) == want, "the new exe did not land");
        Expect(File.Exists(self + ".old"), "the previous build was not kept");
        Expect(!File.Exists(self + ".new"), "a staging file was left behind");

        // A truncated download must be refused without touching the installed exe.
        string small = Path.Combine(root, "small.exe");
        Write(small, 4096, 40);
        string before = Sha(self);
        object[] bad = new object[] { self, small, null };
        bool refused = !(bool)swap.Invoke(null, bad);
        Expect(refused, "a truncated exe was accepted");
        Expect(Sha(self) == before, "the installed exe changed after a refused swap");
        TryDelete(root);
    }

    static void LogRedact()
    {
        Type t = asm.GetType("Amc.LyricsService");
        MethodInfo m = t.GetMethod("Redact", BindingFlags.Public | BindingFlags.Static);
        Expect(m != null, "LyricsService.Redact is missing");
        string user = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string appdata = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);

        string r1 = (string)m.Invoke(null, new object[] { user + "\\Documents\\foo.lrc" });
        Expect(r1.StartsWith("%USERPROFILE%"), "user folder survived: " + r1);
        Expect(r1.EndsWith("foo.lrc"), "leaf name was lost: " + r1);

        string r2 = (string)m.Invoke(null, new object[] { appdata + "\\lx-music-desktop\\x.json" });
        Expect(r2.StartsWith("%APPDATA%"), "appdata survived: " + r2);

        string r3 = (string)m.Invoke(null, new object[] { "D:\\games\\steam\\library.vdf" });
        Expect(r3 == "...\\library.vdf", "generic drive path became '" + r3 + "'");

        string r4 = (string)m.Invoke(null, new object[] { "mail me at somebody@example.com" });
        Expect(r4 == "mail me at [email]", "email survived: " + r4);

        // ordinary log text has to come through untouched
        string r5 = (string)m.Invoke(null, new object[] { "tick fps=60 pos=12.3" });
        Expect(r5 == "tick fps=60 pos=12.3", "plain text changed: " + r5);
    }

    static void LogRotation()
    {
        Type svc = asm.GetType("Amc.LyricsService");
        Type cfg = asm.GetType("Amc.Config");
        FieldInfo dirField = cfg.GetField("_dir", BindingFlags.NonPublic | BindingFlags.Static);
        Expect(dirField != null, "Config._dir is missing");
        object oldDir = dirField.GetValue(null);
        string dir = Path.Combine(TempRoot(), "logrot");
        try
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
            Directory.CreateDirectory(dir);
            dirField.SetValue(null, dir);

            File.WriteAllText(Path.Combine(dir, "amc.log"), new string('x', 5 * 1024 * 1024 + 512));
            svc.GetMethod("Log").Invoke(null, new object[] { "rotation probe" });

            string cur = Path.Combine(dir, "amc.log");
            string old = Path.Combine(dir, "amc.log.1");
            Expect(File.Exists(old), "the 5 MB log was not rotated");
            Expect(File.ReadAllText(old).Length >= 5 * 1024 * 1024, "the rotated copy lost content");
            Expect(new FileInfo(cur).Length < 4096, "the fresh log is " + new FileInfo(cur).Length + " bytes");
            Expect(File.ReadAllText(cur).Contains("rotation probe"), "the probe line is missing");
        }
        finally
        {
            dirField.SetValue(null, oldDir);
        }
    }

    static void PlaybackClockWalk()
    {
        Type t = asm.GetType("Amc.PlaybackSession");
        Expect(t != null, "PlaybackSession type not found");
        if (t == null) return;
        object s = Activator.CreateInstance(t, true);
        MethodInfo adv = t.GetMethod("Advance");
        FieldInfo pos = t.GetField("Position");
        FieldInfo endHold = t.GetField("EndHold");
        FieldInfo endAt = t.GetField("EndHoldAt");
        DateTime now = new DateTime(2026, 12, 10, 1, 0, 0, DateTimeKind.Local);

        // A real discontinuity snaps instead of being slewed away.
        pos.SetValue(s, 10.0);
        adv.Invoke(s, new object[] { 12.0, 200.0, true, false, false, 0.016, now });
        Expect(Near((double)pos.GetValue(s), 12.0), "snap: " + pos.GetValue(s));

        // A small error is walked at 10%, capped to 30% of dt and never overshooting.
        adv.Invoke(s, new object[] { 12.5, 200.0, true, false, false, 0.016, now });
        double walked = (double)pos.GetValue(s);
        Expect(Near(walked, 12.0 + 0.016 + 0.0048), "slew: " + walked);

        // An untrusted player is followed forward-only, never dragged backwards.
        pos.SetValue(s, 10.0);
        adv.Invoke(s, new object[] { 5.0, 200.0, true, false, true, 0.016, now });
        Expect(Near((double)pos.GetValue(s), 5.35), "untrusted: " + pos.GetValue(s));

        // Reaching the end latches there instead of bouncing back to zero.
        pos.SetValue(s, 199.8);
        adv.Invoke(s, new object[] { 199.9, 200.0, true, false, false, 0.016, now });
        Expect((bool)endHold.GetValue(s), "end latch flag");
        Expect(Near((double)pos.GetValue(s), 200.0), "end latch pos: " + pos.GetValue(s));

        // A player that reports zero for more than 2.5 s is a new track, not the boundary.
        endAt.SetValue(s, now.AddSeconds(-3));
        adv.Invoke(s, new object[] { 0.0, 200.0, true, false, false, 0.016, now });
        Expect(!(bool)endHold.GetValue(s), "end hold was not released");
        Expect((double)pos.GetValue(s) < 1.0, "position after release: " + pos.GetValue(s));
    }

    static bool Near(double a, double b)
    {
        return Math.Abs(a - b) < 0.02;
    }

    static void LyricCacheIo()
    {
        Type cache = asm.GetType("Amc.LyricCache");
        Expect(cache != null, "Amc.LyricCache is missing");
        string dir = Temp("lyriccache");
        cache.GetMethod("UseDirForTests").Invoke(null, new object[] { dir });
        try
        {
            MethodInfo key = cache.GetMethod("KeyFor");
            string a = (string)key.Invoke(null, new object[] { "Song A", "Artist", 200.1 });
            string same = (string)key.Invoke(null, new object[] { "Song A", "Artist", 203.9 });
            string next = (string)key.Invoke(null, new object[] { "Song A", "Artist", 210.1 });
            Expect(a.Length == 16, "key length is " + a.Length);
            Expect(a == same, "a 4 second wobble rolled the cache key");
            Expect(a != next, "a 10 second jump kept the cache key");

            cache.GetMethod("WriteLrc").Invoke(null, new object[] { a, "[00:01.00]hi" });
            Expect((string)cache.GetMethod("ReadLrc").Invoke(null, new object[] { a }) == "[00:01.00]hi",
                "cached lyric did not round-trip");
            Expect(cache.GetMethod("ReadLrc").Invoke(null, new object[] { "nope" }) == null,
                "a missing entry did not read as null");

            cache.GetMethod("WriteMiss").Invoke(null, new object[] { a });
            Expect((bool)cache.GetMethod("MissFresh").Invoke(null, new object[] { a }),
                "a fresh marker was not accepted");
            string missFile = (string)cache.GetMethod("MissPath").Invoke(null, new object[] { a });
            File.SetLastWriteTime(missFile, DateTime.Now.AddHours(-7));
            Expect(!(bool)cache.GetMethod("MissFresh").Invoke(null, new object[] { a }),
                "a 7 hour old marker was still trusted");

            cache.GetMethod("WriteMiss").Invoke(null, new object[] { next });
            int purged = (int)cache.GetMethod("PurgeMisses").Invoke(null, null);
            Expect(purged == 2, "purged " + purged + " markers, expected 2");

            Expect((long)cache.GetMethod("Bytes").Invoke(null, null) > 0, "cache bytes read 0");
            int cleared = (int)cache.GetMethod("Clear").Invoke(null, null);
            Expect(cleared >= 1, "clear removed nothing");
            Expect((long)cache.GetMethod("Bytes").Invoke(null, null) == 0, "cache was not empty after clear");
        }
        finally
        {
            cache.GetMethod("UseDirForTests").Invoke(null, new object[] { null });
            TryDelete(dir);
        }
    }

    // --- extra lyric rows (translations/romanizations and the row plan) ---

    static object ExtraLine(string text, double time)
    {
        Type t = asm.GetType("Amc.LyricLine");
        object line = Activator.CreateInstance(t, true);
        t.GetField("Time").SetValue(line, time);
        t.GetField("Text").SetValue(line, text);
        return line;
    }

    static void AddExtra(object line, string kind, string lang, string text)
    {
        Type util = asm.GetType("Amc.LyricExtraUtil");
        Type kt = asm.GetType("Amc.LyricExtraKind");
        object k = Enum.Parse(kt, kind);
        util.GetMethod("Add").Invoke(null, new object[] { line, k, lang, text });
    }

    static object ExtraDoc(object[] lines)
    {
        Type lt = asm.GetType("Amc.LyricLine");
        Type listType = typeof(System.Collections.Generic.List<>).MakeGenericType(lt);
        IList list = (IList)Activator.CreateInstance(listType);
        for (int i = 0; i < lines.Length; i++) list.Add(lines[i]);
        Type dt = asm.GetType("Amc.LyricDoc");
        object doc = Activator.CreateInstance(dt, true);
        dt.GetField("Lines").SetValue(doc, list);
        return doc;
    }

    static void LyricExtraPick()
    {
        Type util = asm.GetType("Amc.LyricExtraUtil");
        Type kt = asm.GetType("Amc.LyricExtraKind");
        Expect(util != null && kt != null, "extra lyric helper types are missing");
        if (util == null || kt == null) return;
        object line = ExtraLine("original", 0);
        AddExtra(line, "Translation", "zh-Hant", "繁體");
        AddExtra(line, "Translation", "zh-Hans", "简体");
        AddExtra(line, "Translation", "en", "English");
        AddExtra(line, "Translation", "", "untagged");
        AddExtra(line, "Romanization", "ja-Latn", "romaji");

        MethodInfo pick = util.GetMethod("PickText");
        Func<string, string, string> p = delegate(string kind, string lang)
        {
            return (string)pick.Invoke(null, new object[] { line, Enum.Parse(kt, kind), lang });
        };
        Expect(p("Translation", "zh-Hans") == "简体", "exact zh-Hans was not preferred");
        Expect(p("Translation", "en") == "English", "exact en failed");
        Expect(p("Translation", "") == "简体", "auto language did not prefer zh-Hans");
        Expect(p("Translation", "fr") == "untagged", "untagged fallback failed");
        Expect(p("Romanization", "") == "romaji", "romanization pick failed");
        Expect(p("Romanization", "ja-Latn") == "romaji", "exact romanization failed");

        MethodInfo norm = util.GetMethod("NormalizeOrder");
        Expect((string)norm.Invoke(null, new object[] { "bogus, NEXT,translation,next,romanization" }) ==
            "next,translation,romanization", "order was not normalized/deduped");
        Expect((string)norm.Invoke(null, new object[] { "" }) == "translation,next,romanization",
            "empty order did not fall back to default");
        Expect((string)norm.Invoke(null, new object[] { "bogus" }) == "translation,next,romanization",
            "invalid order did not fall back to default");
    }

    static void LyricExtraPlan()
    {
        Type plan = asm.GetType("Amc.LyricRowPlan");
        Type rt = asm.GetType("Amc.LyricRowKind");
        Expect(plan != null && rt != null, "LyricRowPlan is missing");
        if (plan == null || rt == null) return;
        MethodInfo build = plan.GetMethod("Build");
        object[] lines = new object[5];
        for (int i = 0; i < lines.Length; i++) lines[i] = ExtraLine("L" + i, i);
        AddExtra(lines[1], "Translation", "zh-Hans", "T1");
        AddExtra(lines[1], "Romanization", "ja-Latn", "R1");
        object doc = ExtraDoc(lines);

        Func<int, int, int, bool, string, string, bool, object[]> b = delegate(int active, int rowCount, int activeRow,
            bool extra, string order, string lang, bool showSame)
        {
            Array arr = (Array)build.Invoke(null, new object[] { doc, active, rowCount, activeRow, extra, order, lang, false, showSame });
            object[] outRows = new object[arr.Length];
            for (int i = 0; i < arr.Length; i++) outRows[i] = arr.GetValue(i);
            return outRows;
        };
        Func<object, string> text = delegate(object r) { return (string)r.GetType().GetField("Text").GetValue(r); };
        Func<object, string> kind = delegate(object r) { return r.GetType().GetField("Kind").GetValue(r).ToString(); };
        Func<object, int> index = delegate(object r) { return (int)r.GetType().GetField("LineIndex").GetValue(r); };
        Func<object, bool> isActive = delegate(object r) { return (bool)r.GetType().GetField("IsActive").GetValue(r); };

        object[] rows = b(1, 4, 2, true, "translation,next,romanization", "", false);
        Expect(rows.Length == 4, "plan returned " + rows.Length + " rows");
        Expect(text(rows[0]) == "L0" && kind(rows[0]) == "Original", "upper row is not L0");
        Expect(text(rows[1]) == "L1" && isActive(rows[1]), "active row is not L1");
        Expect(text(rows[2]) == "T1" && kind(rows[2]) == "Translation" && index(rows[2]) == 1,
            "translation slot wrong: " + text(rows[2]));
        Expect(text(rows[3]) == "L2" && kind(rows[3]) == "Next" && index(rows[3]) == 2,
            "next slot wrong: " + text(rows[3]));

        rows = b(1, 4, 2, true, "translation,romanization,next", "", false);
        Expect(text(rows[2]) == "T1" && text(rows[3]) == "R1" && kind(rows[3]) == "Romanization",
            "translation/romanization order failed: " + text(rows[2]) + "/" + text(rows[3]));

        rows = b(1, 4, 2, true, "translation,next,romanization", "en", false);
        Expect(text(rows[2]) == "L2" && kind(rows[2]) == "Next", "missing language did not fall back to next");
        Expect(text(rows[3]) == "L3" && kind(rows[3]) == "Next", "second fallback row is not L3");

        rows = b(1, 4, 2, false, "translation,next,romanization", "", false);
        Expect(text(rows[2]) == "L2" && text(rows[3]) == "L3", "extra-off plan changed the old window");
        Expect(kind(rows[2]) == "Original" && kind(rows[3]) == "Original", "extra-off kinds are not Original");

        rows = b(1, 3, 3, true, "translation,next,romanization", "", false);
        Expect(text(rows[1]) == "L0" && text(rows[2]) == "L1" && isActive(rows[2]),
            "active-row=3 window is wrong");

        rows = b(4, 3, 2, true, "translation,next,romanization", "", false);
        Expect(text(rows[2]) == "" && index(rows[2]) == -1, "last line should leave the lower slot blank");

        object[] sameLines = new object[2];
        sameLines[0] = ExtraLine("repeat", 0);
        sameLines[1] = ExtraLine("next", 2);
        AddExtra(sameLines[0], "Translation", "zh-Hans", "repeat");
        doc = ExtraDoc(sameLines);
        rows = b(0, 3, 2, true, "translation,next,romanization", "", false);
        Expect(text(rows[2]) == "next" && kind(rows[2]) == "Next",
            "same-text translation must be hidden when the switch is off");
        rows = b(0, 3, 2, true, "translation,next,romanization", "", true);
        Expect(text(rows[2]) == "repeat" && kind(rows[2]) == "Translation",
            "same-text translation must fill the translation slot when the switch is on");
    }

    static void TtmlExtras()
    {
        Type tt = asm.GetType("Amc.TtmlSource", true);
        MethodInfo parse = tt.GetMethod("Parse", BindingFlags.NonPublic | BindingFlags.Static);
        Expect(parse != null, "TtmlSource.Parse is missing");
        if (parse == null) return;
        string xml = @"<?xml version=""1.0"" encoding=""utf-8""?>
<tt xmlns=""http://www.w3.org/ns/ttml"" xmlns:ttm=""http://www.w3.org/ns/ttml#metadata"" xmlns:itunes=""http://music.apple.com/lyric/1"">
  <head><metadata><iTunesMetadata>
    <translations><translation xml:lang=""zh-Hans""><text for=""L1"" type=""subtitle"">你好世界</text></translation></translations>
    <transliterations><transliteration xml:lang=""ja-Latn""><text for=""L1"">ni hao</text></transliteration></transliterations>
  </iTunesMetadata></metadata></head>
  <body><div>
    <p begin=""00:01.000"" end=""00:03.000"" itunes:key=""L1""><span begin=""00:01.000"" end=""00:02.000"">Hello</span> <span begin=""00:02.100"" end=""00:02.800"">world</span><span ttm:role=""x-translation"" xml:lang=""zh-Hans"">行内译文</span><span ttm:role=""x-roman"" xml:lang=""ja-Latn"">halloo</span></p>
    <p begin=""00:04.000"" end=""00:05.000"">Second line</p>
    <p begin=""00:06.000"" end=""00:07.000"">Third line</p>
  </div></body>
</tt>";
        object doc = parse.Invoke(null, new object[] { xml });
        Expect(doc != null, "TTML with extras did not parse");
        if (doc == null) return;
        IList lines = Lines(doc);
        Expect(lines.Count == 3, "TTML line count is " + lines.Count);
        Expect(Line(doc, 0) == "Hello world", "TTML main line: " + Line(doc, 0));
        Expect(Line(doc, 0).IndexOf("你好世界", StringComparison.Ordinal) < 0 &&
               Line(doc, 0).IndexOf("行内译文", StringComparison.Ordinal) < 0 &&
               Line(doc, 0).IndexOf("halloo", StringComparison.Ordinal) < 0,
               "TTML extras leaked into the sung line");
        IList extras = ExtrasAt(doc, 0);
        Expect(extras != null && extras.Count >= 4, "TTML extras count: " + (extras == null ? -1 : extras.Count));
        bool headZh = false, headRoma = false, inlineZh = false, inlineRoma = false;
        if (extras != null)
        {
            foreach (object x in extras)
            {
                string kind = Field(x, "Kind").ToString(), lang = (string)Field(x, "Lang"), text = (string)Field(x, "Text");
                if (kind == "Translation" && lang == "zh-Hans" && text == "你好世界") headZh = true;
                if (kind == "Romanization" && lang == "ja-Latn" && text == "ni hao") headRoma = true;
                if (kind == "Translation" && lang == "zh-Hans" && text == "行内译文") inlineZh = true;
                if (kind == "Romanization" && lang == "ja-Latn" && text == "halloo") inlineRoma = true;
            }
        }
        Expect(headZh && headRoma && inlineZh && inlineRoma, "TTML extras missing head or inline rows");
    }

    static void LyricExtraProviders()
    {
        Type src = asm.GetType("Amc.LyricExtraSource", true);
        MethodInfo attach = src.GetMethod("AttachLrc", BindingFlags.Public | BindingFlags.Static);
        MethodInfo merge = src.GetMethod("Merge", BindingFlags.Public | BindingFlags.Static);
        MethodInfo decode = src.GetMethod("DecodeField", BindingFlags.Public | BindingFlags.Static);
        Type kt = asm.GetType("Amc.LyricExtraKind", true);
        Expect(attach != null && merge != null && decode != null && kt != null, "extra source helpers missing");
        if (attach == null || merge == null || decode == null || kt == null) return;

        object doc = Parse("[00:01.00]Hello\n[00:02.00]World\n", "unit");
        int added = (int)attach.Invoke(null, new object[] { doc, "[00:01.08]你好\n[00:02.00]世界\n[00:09.00]orphan", Enum.Parse(kt, "Translation"), "zh-Hans" });
        Expect(added == 2, "AttachLrc added " + added + ", expected 2");
        Expect(Lines(doc).Count == 2, "AttachLrc changed the sung line count");
        Expect(ExtrasAt(doc, 0).Count == 1 && (string)Field(ExtrasAt(doc, 0)[0], "Text") == "你好", "AttachLrc missed row 0");

        string encoded = Convert.ToBase64String(Encoding.UTF8.GetBytes("[00:01.00]decoded"));
        Expect((string)decode.Invoke(null, new object[] { encoded }) == "[00:01.00]decoded", "DecodeField did not decode base64 LRC");
        Expect((string)decode.Invoke(null, new object[] { "[00:01.00]plain" }) == "[00:01.00]plain", "DecodeField damaged plain LRC");

        object p = ExtraDoc(new object[] { ExtraLine("Hello", 1.0), ExtraLine("World", 2.0) });
        AddExtra(Lines(p)[0], "Translation", "zh-Hans", "keep");
        object o = ExtraDoc(new object[] { ExtraLine("Hello", 1.0), ExtraLine("World", 2.0) });
        AddExtra(Lines(o)[0], "Translation", "zh-Hans", "duplicate should not overwrite");
        AddExtra(Lines(o)[0], "Translation", "zh-Hant", "繁體");
        AddExtra(Lines(o)[0], "Romanization", "ja-Latn", "romaji");
        int copied = (int)merge.Invoke(null, new object[] { p, o });
        Expect(copied == 2, "Merge copied " + copied + ", expected 2");
        IList px = ExtrasAt(p, 0);
        Expect(px.Count == 3, "Merge primary extras: " + px.Count);
        bool kept = false, gotZh = false, gotRoma = false;
        foreach (object x in px)
        {
            if ((string)Field(x, "Text") == "keep") kept = true;
            if ((string)Field(x, "Text") == "繁體") gotZh = true;
            if ((string)Field(x, "Text") == "romaji") gotRoma = true;
        }
        Expect(kept && gotZh && gotRoma, "Merge lost or overwrote an extra");

        // Cross-provider sheets differ in timestamp, transcription and even line
        // splitting: lrclib splits "Oh-oh-oh-oh / You make me" while QQ keeps one
        // "Ohhhh you make me" row. The extra must still reach all sung rows.
        object p2 = ExtraDoc(new object[]
        {
            ExtraLine("We are one", 22.69),
            ExtraLine("Oh-oh-oh-oh", 30.58),
            ExtraLine("You make me", 32.35),
            ExtraLine("Final line", 40.0)
        });
        object o2 = ExtraDoc(new object[]
        {
            ExtraLine("We are one", 23.12),
            ExtraLine("Ohhhh you make me", 30.48),
            ExtraLine("Final line", 40.5)
        });
        AddExtra(Lines(o2)[0], "Translation", "zh-Hans", "我们是一体的");
        AddExtra(Lines(o2)[1], "Translation", "zh-Hans", "你让我着迷");
        AddExtra(Lines(o2)[2], "Translation", "zh-Hans", "最后");
        int offsetCopied = (int)merge.Invoke(null, new object[] { p2, o2 });
        Expect(offsetCopied == 4, "offset merge copied " + offsetCopied + ", expected 4");
        Expect(ExtrasAt(p2, 1).Count == 1 && (string)Field(ExtrasAt(p2, 1)[0], "Text") == "你让我着迷",
            "offset row did not receive the translation");
        Expect(ExtrasAt(p2, 2).Count == 1 && (string)Field(ExtrasAt(p2, 2)[0], "Text") == "你让我着迷",
            "split row did not inherit the translation across the merged span");

        object j = asm.GetType("Amc.J", true).GetMethod("Parse").Invoke(null, new object[] {
            "{\"tlyric\":{\"lyric\":\"[00:01.00]你好\\n[00:02.00]世界\"},\"romalrc\":{\"lyric\":\"[00:01.00]ni hao\\n[00:02.00]shi jie\"}}" });
        Type svc = asm.GetType("Amc.LyricsService", true);
        MethodInfo ne = svc.GetMethod("AttachNeteaseExtras", BindingFlags.NonPublic | BindingFlags.Static);
        Expect(ne != null, "AttachNeteaseExtras is missing");
        if (ne != null)
        {
            ne.Invoke(null, new object[] { j, doc });
            Expect(ExtrasAt(doc, 0).Count >= 2, "NetEase tlyric/romalrc were not attached");
        }
    }

    static void LyricExtraSetting()
    {
        Type t = asm.GetType("Amc.Config", true);
        object cfg = Activator.CreateInstance(t);
        FieldInfo extra = t.GetField("LyricExtra", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        FieldInfo single = t.GetField("LyricSingleExtra", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        FieldInfo singleOpacity = t.GetField("LyricSingleOpacity", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        FieldInfo singleScale = t.GetField("LyricSingleScale", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        FieldInfo singleGap = t.GetField("LyricSingleGap", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        FieldInfo extraScroll = t.GetField("LyricExtraScroll", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        FieldInfo placeholderOriginal = t.GetField("LyricExtraPlaceholderOriginal", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        FieldInfo sameText = t.GetField("LyricExtraSameText", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        FieldInfo order = t.GetField("LyricExtraOrder", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        FieldInfo lang = t.GetField("LyricExtraLang", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        Expect(extra != null && single != null && singleOpacity != null && singleScale != null && singleGap != null &&
               extraScroll != null && placeholderOriginal != null && sameText != null && order != null && lang != null,
               "extra lyric config fields missing");
        if (extra == null || single == null || singleOpacity == null || singleScale == null || singleGap == null ||
            extraScroll == null || placeholderOriginal == null || sameText == null || order == null || lang == null) return;
        Expect((bool)extra.GetValue(cfg) == false, "LyricExtra must default to false");
        Expect((bool)single.GetValue(cfg) == false, "LyricSingleExtra must default to false");
        Expect(Math.Abs((double)singleOpacity.GetValue(cfg) - 0.45) < 0.001, "LyricSingleOpacity default is wrong");
        Expect(Math.Abs((double)singleScale.GetValue(cfg) - 1.0) < 0.001, "LyricSingleScale default is wrong");
        Expect(Math.Abs((double)singleGap.GetValue(cfg) - 4.0) < 0.001, "LyricSingleGap default is wrong");
        Expect((bool)extraScroll.GetValue(cfg) == false, "LyricExtraScroll must default to false");
        Expect((bool)placeholderOriginal.GetValue(cfg) == false,
            "LyricExtraPlaceholderOriginal must default to false");
        Expect((bool)sameText.GetValue(cfg) == false,
            "LyricExtraSameText must default to false");
        MethodInfo apply = t.GetMethod("ApplyKeyCore", BindingFlags.Instance | BindingFlags.NonPublic);
        Expect((bool)apply.Invoke(cfg, new object[] { "LyricExtra", "True" }), "ApplyKeyCore rejected LyricExtra");
        Expect((bool)extra.GetValue(cfg), "LyricExtra=True did not stick");
        Expect((bool)apply.Invoke(cfg, new object[] { "LyricSingleExtra", "True" }), "ApplyKeyCore rejected LyricSingleExtra");
        Expect((bool)single.GetValue(cfg), "LyricSingleExtra=True did not stick");
        Expect((bool)apply.Invoke(cfg, new object[] { "LyricSingleOpacity", "0.70" }), "ApplyKeyCore rejected LyricSingleOpacity");
        Expect((bool)apply.Invoke(cfg, new object[] { "LyricSingleScale", "1.25" }), "ApplyKeyCore rejected LyricSingleScale");
        Expect((bool)apply.Invoke(cfg, new object[] { "LyricSingleGap", "8" }), "ApplyKeyCore rejected LyricSingleGap");
        Expect((bool)apply.Invoke(cfg, new object[] { "LyricExtraScroll", "True" }), "ApplyKeyCore rejected LyricExtraScroll");
        Expect((bool)extraScroll.GetValue(cfg), "LyricExtraScroll=True did not stick");
        Expect((bool)apply.Invoke(cfg, new object[] { "LyricExtraPlaceholderOriginal", "True" }),
            "ApplyKeyCore rejected LyricExtraPlaceholderOriginal");
        Expect((bool)placeholderOriginal.GetValue(cfg),
            "LyricExtraPlaceholderOriginal=True did not stick");
        Expect((bool)apply.Invoke(cfg, new object[] { "LyricExtraSameText", "True" }),
            "ApplyKeyCore rejected LyricExtraSameText");
        Expect((bool)sameText.GetValue(cfg), "LyricExtraSameText=True did not stick");
        Expect(Math.Abs((double)singleOpacity.GetValue(cfg) - 0.70) < 0.001 &&
               Math.Abs((double)singleScale.GetValue(cfg) - 1.25) < 0.001 &&
               Math.Abs((double)singleGap.GetValue(cfg) - 8.0) < 0.001, "single translation style keys did not stick");
        Expect((string)order.GetValue(cfg) == "translation,next,romanization", "LyricExtraOrder default is wrong");
        apply.Invoke(cfg, new object[] { "LyricExtraOrder", "romanization, NEXT,translation,next" });
        Expect((string)order.GetValue(cfg) == "romanization,next,translation", "LyricExtraOrder was not normalized");
        apply.Invoke(cfg, new object[] { "LyricExtraLang", "zh-Hans" });
        string dump = (string)t.GetMethod("Dump", BindingFlags.Instance | BindingFlags.Public).Invoke(cfg, null);
        Expect(dump.IndexOf("LyricExtra=True", StringComparison.Ordinal) >= 0 &&
               dump.IndexOf("LyricSingleExtra=True", StringComparison.Ordinal) >= 0 &&
               dump.IndexOf("LyricSingleOpacity=0.7", StringComparison.Ordinal) >= 0 &&
               dump.IndexOf("LyricSingleScale=1.25", StringComparison.Ordinal) >= 0 &&
               dump.IndexOf("LyricSingleGap=8", StringComparison.Ordinal) >= 0 &&
               dump.IndexOf("LyricExtraScroll=True", StringComparison.Ordinal) >= 0 &&
               dump.IndexOf("LyricExtraPlaceholderOriginal=True", StringComparison.Ordinal) >= 0 &&
               dump.IndexOf("LyricExtraSameText=True", StringComparison.Ordinal) >= 0 &&
               dump.IndexOf("LyricExtraOrder=romanization,next,translation", StringComparison.Ordinal) >= 0 &&
               dump.IndexOf("LyricExtraLang=zh-Hans", StringComparison.Ordinal) >= 0,
               "Dump omitted the extra lyric settings");
        IEnumerable pairs = t.GetMethod("LookPairs").Invoke(cfg, null) as IEnumerable;
        bool found = false;
        bool foundSingle = false;
        bool foundOpacity = false;
        bool foundScale = false;
        bool foundGap = false;
        bool foundScroll = false;
        bool foundPlaceholder = false;
        bool foundSameText = false;
        foreach (string pair in pairs)
        {
            if (pair != null && pair.StartsWith("LyricExtraOrder=", StringComparison.Ordinal)) found = true;
            if (pair != null && pair.StartsWith("LyricSingleExtra=True", StringComparison.Ordinal)) foundSingle = true;
            if (pair != null && pair.StartsWith("LyricSingleOpacity=0.7", StringComparison.Ordinal)) foundOpacity = true;
            if (pair != null && pair.StartsWith("LyricSingleScale=1.25", StringComparison.Ordinal)) foundScale = true;
            if (pair != null && pair.StartsWith("LyricSingleGap=8", StringComparison.Ordinal)) foundGap = true;
            if (pair != null && pair.StartsWith("LyricExtraScroll=True", StringComparison.Ordinal)) foundScroll = true;
            if (pair != null && pair.StartsWith("LyricExtraPlaceholderOriginal=True", StringComparison.Ordinal)) foundPlaceholder = true;
            if (pair != null && pair.StartsWith("LyricExtraSameText=True", StringComparison.Ordinal)) foundSameText = true;
        }
        Expect(found, "LookPairs did not carry LyricExtraOrder");
        Expect(foundSingle, "LookPairs did not carry LyricSingleExtra");
        Expect(foundOpacity && foundScale && foundGap, "LookPairs did not carry single translation styles");
        Expect(foundScroll, "LookPairs did not carry LyricExtraScroll");
        Expect(foundPlaceholder, "LookPairs did not carry LyricExtraPlaceholderOriginal");
        Expect(foundSameText, "LookPairs did not carry LyricExtraSameText");
        singleOpacity.SetValue(cfg, 0.0);
        singleScale.SetValue(cfg, 9.0);
        singleGap.SetValue(cfg, 99.0);
        MethodInfo clamp = t.GetMethod("ClampAll", BindingFlags.Instance | BindingFlags.NonPublic);
        clamp.Invoke(cfg, null);
        Expect(Math.Abs((double)singleOpacity.GetValue(cfg) - 0.1) < 0.001 &&
               Math.Abs((double)singleScale.GetValue(cfg) - 1.5) < 0.001 &&
               Math.Abs((double)singleGap.GetValue(cfg) - 24.0) < 0.001, "single translation style clamp is wrong");
        apply.Invoke(cfg, new object[] { "LyricExtra", "False" });
        t.GetMethod("ResetLookOff").Invoke(cfg, null);
        Expect(!(bool)extra.GetValue(cfg), "ResetLookOff left LyricExtra on");
        Expect(!(bool)single.GetValue(cfg), "ResetLookOff left LyricSingleExtra on");
        Expect(!(bool)extraScroll.GetValue(cfg), "ResetLookOff left LyricExtraScroll on");
        Expect(!(bool)placeholderOriginal.GetValue(cfg),
            "ResetLookOff left LyricExtraPlaceholderOriginal on");
        Expect(!(bool)sameText.GetValue(cfg),
            "ResetLookOff left LyricExtraSameText on");

        object parsed = Parse("#src=unit\n#extra=1\n[00:01.00]hello\n", "unit");
        Expect((bool)Field(parsed, "ExtraChecked"), "parse did not remember #extra=1");
        Expect((int)Field(parsed, "ExtraFormat") == 1, "parse did not remember ExtraFormat 1");
        object old = Parse("#src=unit\n[00:01.00]hello\n", "unit");
        Expect(!(bool)Field(old, "ExtraChecked"), "old cache was marked as extra-checked");
        Expect((int)Field(old, "ExtraFormat") == 0, "old cache got a new extra format");

        // SelfCheck feeds a scratch Config with factory defaults through ApplyKeyCore.
        // That must not leak those defaults onto the live static flags.
        Type svc = asm.GetType("Amc.LyricsService", true);
        FieldInfo wanted = svc.GetField("ExtraWanted", BindingFlags.Public | BindingFlags.Static);
        FieldInfo placeholderWanted = svc.GetField("PlaceholderWanted", BindingFlags.Public | BindingFlags.Static);
        FieldInfo sameWanted = svc.GetField("SameTextWanted", BindingFlags.Public | BindingFlags.Static);
        Type ttml = asm.GetType("Amc.TtmlSource", true);
        FieldInfo enabled = ttml.GetField("Enabled", BindingFlags.Public | BindingFlags.Static);
        Expect(wanted != null && placeholderWanted != null && sameWanted != null && enabled != null,
            "extra static flags missing");
        if (wanted != null && placeholderWanted != null && sameWanted != null && enabled != null)
        {
            wanted.SetValue(null, true);
            placeholderWanted.SetValue(null, true);
            sameWanted.SetValue(null, true);
            enabled.SetValue(null, false);
            apply.Invoke(cfg, new object[] { "LyricExtra", "False" });
            apply.Invoke(cfg, new object[] { "LyricSingleExtra", "True" });
            Expect((bool)wanted.GetValue(null), "single-line extra did not enable lyric extras");
            apply.Invoke(cfg, new object[] { "LyricExtra", "True" });
            apply.Invoke(cfg, new object[] { "LyricSingleExtra", "False" });
            Expect((bool)wanted.GetValue(null), "turning single-line extra off disabled multi-line extras");
            apply.Invoke(cfg, new object[] { "LyricExtraPlaceholderOriginal", "True" });
            Expect((bool)placeholderWanted.GetValue(null), "placeholder switch did not enable placeholder search");
            apply.Invoke(cfg, new object[] { "LyricExtraSameText", "True" });
            Expect((bool)sameWanted.GetValue(null), "same-text switch did not enable same-text search");
            t.GetMethod("SelfCheck", BindingFlags.Instance | BindingFlags.Public).Invoke(cfg, null);
            Expect((bool)wanted.GetValue(null), "SelfCheck reset ExtraWanted to the probe default");
            Expect((bool)placeholderWanted.GetValue(null), "SelfCheck reset PlaceholderWanted to the probe default");
            Expect((bool)sameWanted.GetValue(null), "SelfCheck reset SameTextWanted to the probe default");
            Expect(!(bool)enabled.GetValue(null), "SelfCheck reset TtmlSource.Enabled to the probe default");
            wanted.SetValue(null, false);
            placeholderWanted.SetValue(null, false);
            sameWanted.SetValue(null, false);
            enabled.SetValue(null, true);
        }
    }

    static void LyricSingleLayout()
    {
        Type t = asm.GetType("Amc.LyricSingle", true);
        MethodInfo rows = t.GetMethod("RowCount", BindingFlags.Public | BindingFlags.Static);
        MethodInfo rh = t.GetMethod("RowHeightFor", BindingFlags.Public | BindingFlags.Static);
        MethodInfo vt = t.GetMethod("VerticalTop", BindingFlags.Public | BindingFlags.Static);
        MethodInfo tr = t.GetMethod("Translation", BindingFlags.Public | BindingFlags.Static);
        MethodInfo scale = t.GetMethod("ScaleOf", BindingFlags.Public | BindingFlags.Static);
        Expect(rows != null && rh != null && vt != null && tr != null && scale != null, "LyricSingle helpers missing");
        if (rows == null || rh == null || vt == null || tr == null || scale == null) return;

        Expect((int)rows.Invoke(null, new object[] { false, 5, false }) == 1, "single off must stay at one row");
        Expect((int)rows.Invoke(null, new object[] { false, 5, true }) == 2, "single on must reserve two rows");
        Expect((int)rows.Invoke(null, new object[] { true, 5, true }) == 5, "multi rows must ignore the single-line switch");
        double h1 = (double)rh.Invoke(null, new object[] { false, true, 20.0, 4.0, 1.15 });
        double hBase = (double)rh.Invoke(null, new object[] { false, true, 20.0, 4.0, 1.0 });
        double hSmall = (double)rh.Invoke(null, new object[] { false, true, 20.0, 4.0, 0.5 });
        double hBig = (double)rh.Invoke(null, new object[] { false, true, 20.0, 4.0, 1.5 });
        double h0 = (double)rh.Invoke(null, new object[] { false, false, 20.0, 4.0, 1.15 });
        double hm = (double)rh.Invoke(null, new object[] { true, false, 20.0, 4.0, 1.15 });
        Expect(h1 > 20.0 && h0 == 0.0 && hm > 20.0, "single-line row height is wrong");
        Expect(hSmall == hBase && hBig > hBase, "single translation scale must only grow the two-row height");
        Expect(Math.Abs((double)scale.Invoke(null, new object[] { 0.1 }) - 0.5) < 0.001 &&
               Math.Abs((double)scale.Invoke(null, new object[] { 9.0 }) - 1.5) < 0.001,
               "single translation scale clamp is wrong");
        Expect(Math.Abs((double)vt.Invoke(null, new object[] { true, 25.0, 50.0 })) < 0.001, "translated line was not top-aligned");
        Expect(Math.Abs((double)vt.Invoke(null, new object[] { false, 25.0, 50.0 }) - 12.5) < 0.001,
            "untranslated line was not centred in the two-row box");
        Expect(Math.Abs((double)vt.Invoke(null, new object[] { false, 25.0, 25.0 }) - 12.5) < 0.001,
            "centred fallback for one row is wrong");

        object line = ExtraLine("hello", 1.0);
        AddExtra(line, "Translation", "zh-Hans", "你好");
        AddExtra(line, "Translation", "en", "hi");
        Expect((string)tr.Invoke(null, new object[] { line, "zh-Hans", false, false }) == "你好", "Chinese translation was not picked");
        Expect((string)tr.Invoke(null, new object[] { line, "en", false, false }) == "hi", "English translation was not picked");
        object plain = ExtraLine("hello", 2.0);
        Expect((string)tr.Invoke(null, new object[] { plain, "", false, false }) == "", "a line without translation must return empty text");
        object same = ExtraLine("repeat", 3.0);
        AddExtra(same, "Translation", "zh-Hans", "repeat");
        Expect((string)tr.Invoke(null, new object[] { same, "zh-Hans", false, false }) == "",
            "single-line same-text translation must stay hidden when off");
        Expect((string)tr.Invoke(null, new object[] { same, "zh-Hans", false, true }) == "repeat",
            "single-line same-text translation must show when on");
    }

    static void LyricPlaceholderOriginal()
    {
        Type util = asm.GetType("Amc.LyricExtraUtil", true);
        Type kt = asm.GetType("Amc.LyricExtraKind", true);
        MethodInfo isPh = util.GetMethod("IsPlaceholderText", BindingFlags.Public | BindingFlags.Static);
        MethodInfo pick = util.GetMethod("PickDisplay", BindingFlags.Public | BindingFlags.Static);
        Expect(isPh != null && pick != null, "placeholder helpers missing");
        if (isPh == null || pick == null) return;
        Expect((bool)isPh.Invoke(null, new object[] { "//" }), "// should be a placeholder");
        Expect((bool)isPh.Invoke(null, new object[] { "..." }), "punctuation-only text should be a placeholder");
        Expect(!(bool)isPh.Invoke(null, new object[] { "你好" }), "real translation was treated as a placeholder");
        Expect(!(bool)isPh.Invoke(null, new object[] { "Oh oh" }), "interjection text was treated as a placeholder");

        object line = ExtraLine("oh oh", 1.0);
        AddExtra(line, "Translation", "", "//");
        object translation = Enum.Parse(kt, "Translation");
        object romanization = Enum.Parse(kt, "Romanization");
        Expect(pick.Invoke(null, new object[] { line, translation, "", false, false }) == null,
            "off must still hide a placeholder translation");
        Expect((string)pick.Invoke(null, new object[] { line, translation, "", true, false }) == "oh oh",
            "on must show the original line for a placeholder translation");
        AddExtra(line, "Translation", "en", "real");
        Expect((string)pick.Invoke(null, new object[] { line, translation, "", true, false }) == "real",
            "a real translation must win over a placeholder");
        object romLine = ExtraLine("x", 2.0);
        AddExtra(romLine, "Romanization", "", "??");
        Expect((string)pick.Invoke(null, new object[] { romLine, romanization, "", true, false }) == "??",
            "romanization must not fall back to the original");

        string lrc = "[00:01.00]oh oh\r\n[00:01.00][>]//\r\n[00:01.00][<]??\r\n" +
            "[00:03.00]next\r\n[00:03.00][>]//\r\n";
        object doc = Parse(lrc, "unit", "oh oh", "unit artist");
        Type svc = asm.GetType("Amc.LyricsService");
        MethodInfo sanitize = svc.GetMethod("Sanitize", BindingFlags.NonPublic | BindingFlags.Static);
        object clean = sanitize.Invoke(null, new object[] { doc, "oh oh", "unit artist", 5.0 });
        IList e0 = ExtrasAt(clean, 0);
        Expect(e0 != null && e0.Count == 1 && (string)Field(e0[0], "Text") == "//",
            "sanitize dropped a placeholder translation or kept a placeholder romanization");
        IList e1 = ExtrasAt(clean, 1);
        Expect(e1 != null && e1.Count == 1 && (string)Field(e1[0], "Text") == "//",
            "sanitize dropped the second placeholder translation");

        Type plan = asm.GetType("Amc.LyricRowPlan", true);
        MethodInfo build = plan.GetMethod("Build");
        object[] lines = new object[2];
        lines[0] = ExtraLine("oh oh", 0);
        lines[1] = ExtraLine("next", 3);
        AddExtra(lines[0], "Translation", "", "//");
        object pdoc = ExtraDoc(lines);
        Array offRows = (Array)build.Invoke(null, new object[]
            { pdoc, 0, 3, 2, true, "translation,next,romanization", "", false, false });
        Array onRows = (Array)build.Invoke(null, new object[]
            { pdoc, 0, 3, 2, true, "translation,next,romanization", "", true, false });
        object offSlot = offRows.GetValue(2);
        object onSlot = onRows.GetValue(2);
        Expect((string)Field(offSlot, "Text") == "next" && Field(offSlot, "Kind").ToString() == "Next",
            "off must fall through to the next line");
        Expect((string)Field(onSlot, "Text") == "oh oh" && Field(onSlot, "Kind").ToString() == "Translation",
            "on must put the original line in the translation slot");
    }

    static void LyricSameText()
    {
        Type util = asm.GetType("Amc.LyricExtraUtil", true);
        Type kt = asm.GetType("Amc.LyricExtraKind", true);
        MethodInfo pick = util.GetMethod("PickDisplay", BindingFlags.Public | BindingFlags.Static);
        Expect(pick != null, "PickDisplay is missing");
        if (pick == null) return;
        object translation = Enum.Parse(kt, "Translation");
        object romanization = Enum.Parse(kt, "Romanization");

        object line = ExtraLine("repeat", 1.0);
        AddExtra(line, "Translation", "zh-Hans", "repeat");
        Expect(pick.Invoke(null, new object[] { line, translation, "zh-Hans", false, false }) == null,
            "same-text translation must stay hidden when the switch is off");
        Expect((string)pick.Invoke(null, new object[] { line, translation, "zh-Hans", false, true }) == "repeat",
            "same-text translation must show when the switch is on");
        AddExtra(line, "Translation", "zh-Hans", "译文");
        Expect((string)pick.Invoke(null, new object[] { line, translation, "zh-Hans", false, false }) == "译文",
            "a different translation must still win when same-text is hidden");
        object romLine = ExtraLine("x", 2.0);
        AddExtra(romLine, "Romanization", "", "x");
        Expect((string)pick.Invoke(null, new object[] { romLine, romanization, "", false, true }) == "x",
            "same-text filtering must not apply to romanization");

        string lrc = "[00:01.00]repeat\r\n[00:01.00][>zh-Hans]repeat\r\n[00:01.00][<ja-Latn]repeat\r\n";
        object doc = Parse(lrc, "unit", "repeat", "unit artist");
        Type svc = asm.GetType("Amc.LyricsService");
        MethodInfo sanitize = svc.GetMethod("Sanitize", BindingFlags.NonPublic | BindingFlags.Static);
        object clean = sanitize.Invoke(null, new object[] { doc, "repeat", "unit artist", 5.0 });
        IList e0 = ExtrasAt(clean, 0);
        Expect(e0 != null && e0.Count == 1 && (string)Field(e0[0], "Text") == "repeat" &&
            Field(e0[0], "Kind").ToString() == "Translation",
            "sanitize must keep a same-text translation and drop a same-text romanization");
    }

    static void LyricExtraScrollMath()
    {
        Type t = asm.GetType("Amc.LyricExtraScroll", true);
        MethodInfo over = t.GetMethod("Overflows", BindingFlags.Public | BindingFlags.Static);
        MethodInfo req = t.GetMethod("RequiredWidth", BindingFlags.Public | BindingFlags.Static);
        MethodInfo off = t.GetMethod("Offset", BindingFlags.Public | BindingFlags.Static);
        MethodInfo prog = t.GetMethod("Progress", BindingFlags.Public | BindingFlags.Static);
        Expect(over != null && req != null && off != null && prog != null, "LyricExtraScroll helpers missing");
        if (over == null || req == null || off == null || prog == null) return;
        Expect(!(bool)over.Invoke(null, new object[] { 200.0, 200.0 }), "exact fit must not scroll");
        Expect((bool)over.Invoke(null, new object[] { 300.0, 200.0 }), "long translation must overflow");
        Expect(Math.Abs((double)req.Invoke(null, new object[] { 300.0, 200.0 }) - 301.0) < 0.001,
            "overflowing translation width was not widened");
        Expect(Math.Abs((double)req.Invoke(null, new object[] { 150.0, 200.0 }) - 200.0) < 0.001,
            "short translation must keep the box width");
        Expect(Math.Abs((double)off.Invoke(null, new object[] { 300.0, 200.0, 0.5 }) + 50.0) < 0.001,
            "mid-scroll offset is wrong");
        Expect(Math.Abs((double)off.Invoke(null, new object[] { 150.0, 200.0, 0.5 })) < 0.001,
            "short translation must not move");
        Expect(Math.Abs((double)off.Invoke(null, new object[] { 300.0, 200.0, 1.5 }) + 100.0) < 0.001,
            "scroll offset was not clamped at the tail");
        Expect(Math.Abs((double)prog.Invoke(null, new object[] { 0.46, 0.0, 1.0 }) - 0.5) < 0.001 &&
               Math.Abs((double)prog.Invoke(null, new object[] { -1.0, 0.0, 1.0 })) < 0.001 &&
               Math.Abs((double)prog.Invoke(null, new object[] { 5.0, 0.0, 1.0 }) - 1.0) < 0.001,
               "translation scroll timing is wrong");
    }

    static void ConfigTextIo()
    {
        Type t = asm.GetType("Amc.ConfigStore");
        Expect(t != null, "ConfigStore type not found");
        if (t == null) return;
        MethodInfo parse = t.GetMethod("TryParse");
        MethodInfo usable = t.GetMethod("IsUsable");
        MethodInfo read = t.GetMethod("ReadConfig");
        MethodInfo write = t.GetMethod("WriteAtomic");

        object[] a = new object[] { "  Scale=0.73  ", null, null };
        Expect((bool)parse.Invoke(null, a), "basic line was rejected");
        Expect((string)a[1] == "Scale" && (string)a[2] == "0.73", "basic: " + a[1] + "=" + a[2]);

        Expect(!(bool)parse.Invoke(null, new object[] { "# Scale=1", null, null }), "comment accepted");
        Expect(!(bool)parse.Invoke(null, new object[] { "noequals", null, null }), "no '=' accepted");
        Expect(!(bool)parse.Invoke(null, new object[] { "=value", null, null }), "'=value' accepted");

        a = new object[] { "Preset0=name|a=b;c=d", null, null };
        parse.Invoke(null, a);
        Expect((string)a[1] == "Preset0" && (string)a[2] == "name|a=b;c=d",
               "value with '=' got cut: " + a[2]);

        Expect(!(bool)usable.Invoke(null, new object[] { new string[] { "Other=1" } }), "empty-looking config usable");
        Expect((bool)usable.Invoke(null, new object[] { new string[] { "Scale=1" } }), "Scale line not usable");

        string dir = Temp("cfg");
        try
        {
            string path = Path.Combine(dir, "config.ini");
            write.Invoke(null, new object[] { path, "Scale=0.5\r\nA=1\r\n" });
            Expect(File.Exists(path) && !File.Exists(path + ".tmp"), "first write left no complete file");

            write.Invoke(null, new object[] { path, "Scale=0.6\r\nA=2\r\n" });
            Expect(File.Exists(path + ".bak"), "no .bak after the second write");
            Expect(File.ReadAllLines(path)[0] == "Scale=0.6", "second write did not land");

            File.WriteAllText(path, "");   // a cut-off write
            object[] ra = new object[] { path, false };
            string[] lines = (string[])read.Invoke(null, ra);
            Expect((bool)ra[1], "did not fall back to .bak");
            // The backup holds the previous generation, by design: a cut-off write loses at
            // most the very last edit, never the whole file.
            Expect(lines.Length > 0 && lines[0] == "Scale=0.5", "bak content: " + string.Join("|", lines));
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    // 2026-12-16, lyric-only vector outline switch: off is the old hinted TextBlock.
    // The key must survive ApplyKeyCore, Dump and LookPairs, and a preset that does
    // not mention it must switch it off (ResetLookOff) rather than inherit it.
    static void LyricOutlineSetting()
    {
        Type t = asm.GetType("Amc.Config", true);
        FieldInfo field = t.GetField("LyricOutline", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        if (field == null || field.FieldType != typeof(bool)) throw new Exception("Config.LyricOutline bool field is missing");
        object cfg = Activator.CreateInstance(t);
        if ((bool)field.GetValue(cfg)) throw new Exception("LyricOutline must default to false (keep current WPF text)");
        MethodInfo apply = t.GetMethod("ApplyKeyCore", BindingFlags.Instance | BindingFlags.NonPublic);
        if (apply == null) throw new Exception("Config.ApplyKeyCore is missing");
        if (!(bool)apply.Invoke(cfg, new object[] { "LyricOutline", "True" })) throw new Exception("ApplyKeyCore rejected LyricOutline");
        if (!(bool)field.GetValue(cfg)) throw new Exception("LyricOutline=True did not stick");
        string dump = (string)t.GetMethod("Dump", BindingFlags.Instance | BindingFlags.Public).Invoke(cfg, null);
        if (dump == null || dump.IndexOf("LyricOutline=True", StringComparison.Ordinal) < 0) throw new Exception("Dump omitted LyricOutline");
        IEnumerable pairs = t.GetMethod("LookPairs").Invoke(cfg, null) as IEnumerable;
        bool found = false;
        if (pairs != null)
        {
            foreach (string pair in pairs)
            {
                if (pair != null && pair.StartsWith("LyricOutline=", StringComparison.Ordinal))
                {
                    found = pair == "LyricOutline=True";
                    break;
                }
            }
        }
        if (!found) throw new Exception("LookPairs did not carry LyricOutline=True");
        t.GetMethod("ResetLookOff").Invoke(cfg, null);
        if ((bool)field.GetValue(cfg)) throw new Exception("ResetLookOff left LyricOutline on");
    }

    // 主题配色 is the control room's lighting, not a card look. Five stable ids are stored
    // in StudioTheme; unknown values fall back quietly, and look presets must never carry it.
    static void StudioThemeSetting()
    {
        Type pal = asm.GetType("Amc.StudioPalette", true);
        Array schemes = (Array)pal.GetField("Schemes", BindingFlags.Public | BindingFlags.Static).GetValue(null);
        Expect(schemes.Length == 5, "StudioPalette should offer five control-room schemes");
        Expect((string)pal.GetMethod("Normalize").Invoke(null, new object[] { " PLUM " }) == "plum", "theme ids should trim and fold case");
        Expect((string)pal.GetMethod("Normalize").Invoke(null, new object[] { "retired" }) == "ink", "unknown themes should fall back to ink");
        object plum = pal.GetMethod("Find").Invoke(null, new object[] { "plum" });
        object plumId = plum.GetType().GetField("Id").GetValue(plum);
        Expect((string)plumId == "plum", "Find should resolve the requested scheme");

        Type ct = asm.GetType("Amc.Config", true);
        object cfg = Activator.CreateInstance(ct);
        FieldInfo theme = ct.GetField("StudioTheme", BindingFlags.Public | BindingFlags.Instance);
        Expect(theme != null && (string)theme.GetValue(cfg) == "ink", "Config.StudioTheme should default to ink");
        MethodInfo applyKey = ct.GetMethod("ApplyKeyCore", BindingFlags.Instance | BindingFlags.NonPublic);
        Expect((bool)applyKey.Invoke(cfg, new object[] { "StudioTheme", "plum" }), "ApplyKeyCore rejected StudioTheme=plum");
        Expect((string)theme.GetValue(cfg) == "plum", "StudioTheme=plum did not stick");
        string dump = (string)ct.GetMethod("Dump", BindingFlags.Instance | BindingFlags.Public).Invoke(cfg, null);
        Expect(dump != null && dump.IndexOf("StudioTheme=plum", StringComparison.Ordinal) >= 0, "Dump omitted StudioTheme");
        foreach (string pair in (IEnumerable)ct.GetMethod("LookPairs").Invoke(cfg, null))
            Expect(pair == null || !pair.StartsWith("StudioTheme=", StringComparison.Ordinal), "StudioTheme leaked into card looks");
        ct.GetMethod("ResetLookOff").Invoke(cfg, null);
        Expect((string)theme.GetValue(cfg) == "plum", "ResetLookOff should leave the editor theme alone");

        pal.GetMethod("Apply").Invoke(null, new object[] { "slate" });
        object slate = pal.GetMethod("Find").Invoke(null, new object[] { "slate" });
        object live = pal.GetField("Paper").GetValue(null);
        object want = slate.GetType().GetField("Paper").GetValue(slate);
        Expect(live.ToString() == want.ToString(), "Apply did not repaint the live palette");
        Expect((string)pal.GetField("CurrentId").GetValue(null) == "slate", "Apply did not remember the active id");
        pal.GetMethod("Apply").Invoke(null, new object[] { "ink" });
    }

    static void SeekNeedsNewNumber()
    {
        Type p = asm.GetType("Amc.Players", true);
        System.Reflection.MethodInfo seek = p.GetMethod("IsBackwardSeek", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
        if (seek == null) throw new Exception("IsBackwardSeek is missing");
        Func<bool, bool, double, double, double, bool> ask =
            delegate(bool laggy, bool playing, double rep, double last, double d)
            { return (bool)seek.Invoke(null, new object[] { laggy, playing, rep, last, d }); };

        // Same number repeated while our clock walked ahead: drift, not a seek.
        if (ask(true, true, 17.1, 17.1, -6.1)) throw new Exception("repeated number treated as seek");
        // A real backward drag: new number, big gap.
        if (!ask(true, true, 5.0, 30.0, -25.0)) throw new Exception("real seek ignored");
        // The 0.3 s pause lie is not a seek.
        if (ask(true, true, 0.3, 30.0, -29.7)) throw new Exception("0.3s lie treated as seek");
        // Small gaps are drift.
        if (ask(true, true, 27.0, 30.0, -3.0)) throw new Exception("small gap treated as seek");
        // A trusted player is never "seeking" on our behalf.
        if (ask(false, true, 5.0, 30.0, -25.0)) throw new Exception("trusted player treated as seek");
    }

    static void StuckPositionNotResynced()
    {
        Type p = asm.GetType("Amc.Players", true);
        System.Reflection.MethodInfo f = p.GetMethod("ShouldResync", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static, null,
            new Type[] { typeof(bool), typeof(double), typeof(double), typeof(double) }, null);
        if (f == null) throw new Exception("ShouldResync is missing");
        Func<bool, double, double, double, bool> ask = delegate(bool laggy, double jump, double ad, double moved)
        { return (bool)f.Invoke(null, new object[] { laggy, jump, ad, moved }); };

        // The exact 2026-12-11 user log line: reported pinned at 0.0 while the song plays.
        if (ask(false, 0.00, 8.15, 0.0)) throw new Exception("stuck 0.0 was resynced (bar restarts)");
        // Same for the 8.06 case three seconds later.
        if (ask(false, 0.00, 8.06, 0.0)) throw new Exception("stuck 0.0 was resynced again");
        // A real jump (seek) still follows the player.
        if (!ask(false, 19.41, 19.41, 19.41)) throw new Exception("real jump ignored");
        // Far-off drift that moves a little is still worth a resync.
        if (!ask(false, 0.0, 9.5, 0.5)) throw new Exception("moved drift ignored");
        // Players we never believe keep their own clock.
        if (ask(true, 19.41, 19.41, 19.41)) throw new Exception("laggy player was resynced");
    }

    // 2026-12-12, QQ Music "后来": at the switch the player published the previous track's
    // position (194.18) for one poll, that was what we seeded from, and the real position
    // (4.57) then never changed again -- so repJump/moved were both 0 and the bar sat minutes
    // ahead for the whole song. farStuck is the "8+ s away, report stopped moving" signal.
    static void BadSeedStillResynced()
    {
        Type p = asm.GetType("Amc.Players", true);
        System.Reflection.MethodInfo f = p.GetMethod("ShouldResync", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static, null,
            new Type[] { typeof(bool), typeof(double), typeof(double), typeof(double), typeof(bool) }, null);
        if (f == null) throw new Exception("ShouldResync(laggy, jump, ad, moved, farStuck) is missing");
        Func<bool, double, double, double, bool, bool> ask = delegate(bool laggy, double jump, double ad, double moved, bool farStuck)
        { return (bool)f.Invoke(null, new object[] { laggy, jump, ad, moved, farStuck }); };

        // The exact shape of the QQ log: no jump, nothing moved, 193 s away, report stable.
        if (!ask(false, 0.0, 193.65, 0.0, true)) throw new Exception("bad seed never resynced (bar starts mid-song)");
        // A report that never changes at all (NetEase pinned at 0.0) must not qualify.
        if (ask(false, 0.0, 193.65, 0.0, false)) throw new Exception("stuck number resynced without the seed guard");
        // The laggy family keeps its own clock no matter what.
        if (ask(true, 0.0, 193.65, 0.0, true)) throw new Exception("laggy player resynced by the seed guard");
        // Close enough is not stuck.
        if (ask(false, 0.0, 1.2, 0.0, true)) throw new Exception("small offset treated as a bad seed");
    }

    // A track change starts the clock at zero on purpose; the player's first reports are only
    // believed once one of them agrees with our own clock (2026-12-12, QQ publishing the
    // previous track's 194.18 for a song that was at 4.57).
    static void ZeroStartWindow()
    {
        Type p = asm.GetType("Amc.Players", true);
        System.Reflection.MethodInfo f = p.GetMethod("ZeroStartAccepts", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
        if (f == null) throw new Exception("ZeroStartAccepts is missing");
        Func<double, bool> ask = delegate(double ad) { return (bool)f.Invoke(null, new object[] { ad }); };
        // The number is this song's position now: take it.
        if (!ask(0.0)) throw new Exception("exact report refused");
        if (!ask(1.2)) throw new Exception("close report refused");
        if (!ask(2.5)) throw new Exception("report at the tolerance edge refused");
        // The previous track's number, or anything else far away: keep our own clock.
        if (ask(4.6)) throw new Exception("mid-song report accepted during zero start");
        if (ask(193.65)) throw new Exception("previous track position accepted during zero start");
    }

    static void NetEase4IsLaggy()
    {
        Type p = asm.GetType("Amc.Players", true);
        System.Reflection.MethodInfo lag = p.GetMethod("IsLaggyTimeline", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
        System.Reflection.MethodInfo ne = p.GetMethod("IsNetEase", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
        if (lag == null || ne == null) throw new Exception("IsLaggyTimeline / IsNetEase missing");
        // Owner 2026-12-11: it has its own entry ("myune") and must not answer to NetEase.
        {
            var byKey = p.GetMethod("ByKey", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
            object info = byKey == null ? null : byKey.Invoke(null, new object[] { "myune" });
            if (info == null) throw new Exception("player key myune missing");
            var nameField = info.GetType().GetField("Name");
            if (nameField == null || (string)nameField.GetValue(info) != "Myune Music") throw new Exception("myune display name wrong");
        }
        // Owner 2026-12-11: this client is NOT NetEase - the NetEase checkbox must not claim it.
        if ((bool)ne.Invoke(null, new object[] { "myune_music.exe" })) throw new Exception("myune_music.exe wrongly netease");
        if ((bool)lag.Invoke(null, new object[] { "myune_music.exe" })) throw new Exception("myune_music.exe wrongly laggy");
        if (!(bool)lag.Invoke(null, new object[] { "cloudmusic.exe" })) throw new Exception("cloudmusic.exe regressed");
        if ((bool)lag.Invoke(null, new object[] { "AppleMusic.exe" })) throw new Exception("Apple Music wrongly laggy");
    }

    static void AppleFreshAndReplay()
    {
        Type p = asm.GetType("Amc.Players", true);
        System.Reflection.MethodInfo pin = p.GetMethod("ShouldPinAppleFirstReport", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
        System.Reflection.MethodInfo rep = p.GetMethod("IsAppleReplayRestart", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
        if (pin == null || rep == null) throw new Exception("Apple fresh/replay helpers are missing");
        // A fresh track (reported 0 at seed) free-runs; attaching mid-song still pins.
        if ((bool)pin.Invoke(null, new object[] { true, true, 0.0 })) throw new Exception("fresh Apple start pinned");
        if ((bool)pin.Invoke(null, new object[] { true, true, 1.0 })) throw new Exception("fresh Apple start with reported 1 pinned");
        if (!(bool)pin.Invoke(null, new object[] { true, true, 12.0 })) throw new Exception("mid-song Apple attach did not pin");
        if ((bool)pin.Invoke(null, new object[] { false, true, 0.0 })) throw new Exception("non-Apple was pinned");
        // Same-song replay: old position > 5, report snaps to zero while playing, big jump.
        if (!(bool)rep.Invoke(null, new object[] { true, true, 0.0, 26.0, 26.0 })) throw new Exception("Apple replay not recognised");
        if ((bool)rep.Invoke(null, new object[] { true, true, 4.0, 26.0, 22.0 })) throw new Exception("ordinary seek treated as replay");
        if ((bool)rep.Invoke(null, new object[] { true, false, 0.0, 26.0, 26.0 })) throw new Exception("paused reset treated as replay");
        if ((bool)rep.Invoke(null, new object[] { false, true, 0.0, 26.0, 26.0 })) throw new Exception("non-Apple treated as Apple replay");
        if ((bool)rep.Invoke(null, new object[] { true, true, 0.0, 3.0, 3.0 })) throw new Exception("short-position reset treated as replay");
    }

    static void AppleLagScoped()
    {
        Type p = asm.GetType("Amc.Players", true);
        System.Reflection.MethodInfo lag = p.GetMethod("ReportLagSeconds", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
        System.Reflection.MethodInfo need = p.GetMethod("NeedsSecondCompensation", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
        if (lag == null || need == null) throw new Exception("Players helpers are missing");
        string apple = "AppleInc.AppleMusicWin_nzyj5cx40ttq";
        string kugou = "KuGou.exe";
        double a = (double)lag.Invoke(null, new object[] { apple });
        double k = (double)lag.Invoke(null, new object[] { kugou });
        if (Math.Abs(a - 1.6) > 1e-9) throw new Exception("apple lag=" + a);
        if (Math.Abs(k) > 1e-9) throw new Exception("kugou lag=" + k);
        if (!(bool)need.Invoke(null, new object[] { apple })) throw new Exception("apple not compensated");
        if ((bool)need.Invoke(null, new object[] { kugou })) throw new Exception("kugou compensated");
        if ((bool)need.Invoke(null, new object[] { "" })) throw new Exception("empty aumid compensated");
    }

    // ---------- helpers ----------

    // ---- updater (the 2026-12-11 incident: GitHub sorts assets by name, sig.txt sat after the
    // zip, the old loop broke early and every check reported "not signed") ----------------

    static Type UpdaterType()
    {
        Type t = asm.GetType("Amc.Updater");
        if (t == null) throw new Exception("Amc.Updater is missing");
        return t;
    }

    static void UpdaterField(Type t, string name, object value)
    {
        FieldInfo f = t.GetField(name, BindingFlags.Public | BindingFlags.Static);
        if (f == null) throw new Exception("Updater." + name + " is missing");
        f.SetValue(null, value);
    }

    /// <summary>Writes a fake /releases/latest payload and points the updater at it.</summary>
    static string UpdateFixture(string dir, string digest, string zipPath)
    {
        return UpdateFixture(dir, digest, zipPath, null);
    }

    static string UpdateFixture(string dir, string digest, string zipPath, string assetApiUrl)
    {
        string exe = "Lyricard-v9.9.9.exe";
        string apiField = string.IsNullOrEmpty(assetApiUrl)
            ? ""
            : "\"url\":\"" + assetApiUrl + "\",";
        string json =
            "{\"tag_name\":\"v9.9.9\",\"draft\":false,\"body\":\"# Notes\\nFirst line\",\"assets\":[" +
            "{\"name\":\"" + exe + "\",\"size\":10,\"browser_download_url\":\"file:///nope.exe\"}," +
            "{\"name\":\"sha256sums.txt\",\"size\":12,\"browser_download_url\":\"file:///nope.txt\"}," +
            "{\"name\":\"Lyricard-v9.9.9.zip\",\"size\":100,\"digest\":\"" +
            (digest == null ? "" : "sha256:" + digest) + "\"," + apiField + "\"browser_download_url\":\"" +
            new Uri(zipPath).AbsoluteUri + "\"}," +
            "{\"name\":\"sig.txt\",\"size\":9,\"browser_download_url\":\"file:///nope.sig\"}]}";
        string file = Path.Combine(dir, "release.json");
        File.WriteAllText(file, json, new UTF8Encoding(false));
        return new Uri(file).AbsoluteUri;
    }

    static string MakeReleaseZip(string dir)
    {
        string zip = Path.Combine(dir, "Lyricard-v9.9.9.zip");
        byte[] payload = new byte[4096];
        for (int i = 0; i < payload.Length; i++) payload[i] = (byte)(i * 7 + 3);
        using (var fs = File.Create(zip))
        using (var za = new System.IO.Compression.ZipArchive(fs, System.IO.Compression.ZipArchiveMode.Create))
        {
            var e = za.CreateEntry("Lyricard.exe");
            using (var s = e.Open()) s.Write(payload, 0, payload.Length);
            var r = za.CreateEntry("README.md");
            using (var s = r.Open()) { byte[] t = Encoding.UTF8.GetBytes("readme"); s.Write(t, 0, t.Length); }
        }
        return zip;
    }

    static void UpdateCheckOrder()
    {
        string dir = Temp("updorder");
        try
        {
            Type t = UpdaterType();
            string zip = MakeReleaseZip(dir);
            string digest = Sha(zip).ToLowerInvariant();
            string api = UpdateFixture(dir, digest, zip);
            UpdaterField(t, "ApiUrl", api);
            object info = t.GetMethod("Check").Invoke(null, null);
            Expect(info != null, "no update found");
            string url = (string)info.GetType().GetField("Url").GetValue(info);
            string sha = (string)info.GetType().GetField("Sha256").GetValue(info);
            string tag = (string)info.GetType().GetField("Tag").GetValue(info);
            Expect(url.EndsWith(".zip", StringComparison.OrdinalIgnoreCase), "picked the wrong asset: " + url);
            Expect(sha == digest, "digest not carried over");
            Expect(tag == "v9.9.9", "tag lost");
        }
        finally { TryDelete(dir); }
    }

    static void UpdateCheckAssetApiUrl()
    {
        string dir = Temp("updapi");
        try
        {
            Type t = UpdaterType();
            string zip = MakeReleaseZip(dir);
            string digest = Sha(zip).ToLowerInvariant();
            const string assetApi = "https://api.github.com/repos/Liangpige/Lyricard/releases/assets/880386710";
            string api = UpdateFixture(dir, digest, zip, assetApi);
            UpdaterField(t, "ApiUrl", api);
            object info = t.GetMethod("Check").Invoke(null, null);
            Expect(info != null, "no update found");
            string stored = (string)info.GetType().GetField("AssetApiUrl").GetValue(info);
            Expect(stored == assetApi, "asset API url lost: " + stored);
            string browser = (string)info.GetType().GetField("Url").GetValue(info);
            Expect(browser.EndsWith(".zip", StringComparison.OrdinalIgnoreCase), "browser url changed: " + browser);

            MethodInfo pick = t.GetMethod("PickDownloadUrl", BindingFlags.NonPublic | BindingFlags.Static);
            Expect(pick != null, "Updater.PickDownloadUrl is missing");
            object[] args = new object[] { info, null };
            string picked = (string)pick.Invoke(null, args);
            Expect(picked == assetApi, "download did not prefer the asset API: " + picked);
            Expect((string)args[1] == "application/octet-stream", "wrong Accept for asset API: " + args[1]);
        }
        finally { TryDelete(dir); }
    }

    static void UpdateRequestSettings()
    {
        Type t = UpdaterType();
        Type[] withAccept = new Type[] { typeof(string), typeof(string), typeof(int) };
        MethodInfo req = t.GetMethod("Request", BindingFlags.NonPublic | BindingFlags.Static, null, withAccept, null);
        Expect(req != null, "Updater.Request(url, accept, timeout) is missing");
        var download = (HttpWebRequest)req.Invoke(null,
            new object[] { "https://api.github.com/x", "application/octet-stream", 60000 });
        Expect(download.Accept == "application/octet-stream", "wrong Accept: " + download.Accept);
        Expect(download.Timeout == 60000 && download.ReadWriteTimeout == 60000, "download timeout was not widened");

        MethodInfo check = t.GetMethod("Request", BindingFlags.NonPublic | BindingFlags.Static, null,
            new Type[] { typeof(string) }, null);
        Expect(check != null, "Updater.Request(url) is missing");
        var probe = (HttpWebRequest)check.Invoke(null, new object[] { "https://api.github.com/x" });
        Expect(probe.Accept == "application/vnd.github+json", "check Accept changed: " + probe.Accept);
        Expect(probe.Timeout == 30000 && probe.ReadWriteTimeout == 30000, "check timeout was not widened");
    }

    static void UpdateStartupRetries()
    {
        string dir = Temp("updstart");
        try
        {
            Type t = UpdaterType();
            FieldInfo apiField = t.GetField("ApiUrl", BindingFlags.Public | BindingFlags.Static);
            string old = (string)apiField.GetValue(null);
            try
            {
                UpdaterField(t, "ApiUrl", new Uri(Path.Combine(dir, "missing.json")).AbsoluteUri);
                var logs = new System.Collections.Generic.List<string>();
                MethodInfo startup = t.GetMethod("CheckStartup");
                Expect(startup != null, "Updater.CheckStartup is missing");
                object info = startup.Invoke(null, new object[] { 10, (Action<string>)logs.Add });
                Expect(info == null, "failed check must return null");
                Expect(logs.Count == 2, "startup check did not retry once: " + logs.Count);
                Expect(logs[0].Contains("retrying in"), "first log does not announce the retry: " + logs[0]);
                Expect(logs[1].Contains("after retry"), "second log does not mark the final failure: " + logs[1]);

                string current = Path.Combine(dir, "current.json");
                File.WriteAllText(current,
                    "{\"tag_name\":\"v0.0.1\",\"draft\":false,\"assets\":[]}", new UTF8Encoding(false));
                UpdaterField(t, "ApiUrl", new Uri(current).AbsoluteUri);
                var okLogs = new System.Collections.Generic.List<string>();
                info = startup.Invoke(null, new object[] { 1000, (Action<string>)okLogs.Add });
                Expect(info == null && okLogs.Count == 0, "an up-to-date check logged or retried");
            }
            finally { apiField.SetValue(null, old); }
        }
        finally { TryDelete(dir); }
    }

    static void UpdateFailureLabels()
    {
        Type s = asm.GetType("Amc.Strings");
        Expect(s != null, "Amc.Strings is missing");
        IDictionary zh = (IDictionary)s.GetField("Zh", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
        IDictionary en = (IDictionary)s.GetField("En", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
        Expect((string)zh["upd.fail"] == "检查失败：{0}", "check failure label changed");
        Expect((string)zh["upd.dlFail"] == "下载失败：{0}", "download failure label missing");
        Expect(((string)en["upd.dlFail"]).IndexOf("Download failed", StringComparison.Ordinal) >= 0,
            "english download failure label missing");
    }

    static void UpdateNeedsDigest()
    {
        string dir = Temp("updnodigest");
        try
        {
            Type t = UpdaterType();
            string zip = MakeReleaseZip(dir);
            UpdaterField(t, "ApiUrl", UpdateFixture(dir, null, zip));
            UpdaterField(t, "WorkDir", Path.Combine(dir, "work"));
            object info = t.GetMethod("Check").Invoke(null, null);
            Expect(info != null, "no update found");
            bool threw = false;
            try { t.GetMethod("DownloadExe").Invoke(null, new object[] { info, null }); }
            catch (TargetInvocationException ex) { threw = true; Expect(ex.InnerException.Message.Contains("no sha256"), "wrong error: " + ex.InnerException.Message); }
            Expect(threw, "a release without digest was accepted");
        }
        finally { TryDelete(dir); }
    }

    static void UpdateBadDigest()
    {
        string dir = Temp("updbad");
        try
        {
            Type t = UpdaterType();
            string zip = MakeReleaseZip(dir);
            UpdaterField(t, "ApiUrl", UpdateFixture(dir, new string('0', 64), zip));
            UpdaterField(t, "WorkDir", Path.Combine(dir, "work"));
            object info = t.GetMethod("Check").Invoke(null, null);
            bool threw = false;
            try { t.GetMethod("DownloadExe").Invoke(null, new object[] { info, null }); }
            catch (TargetInvocationException ex) { threw = true; Expect(ex.InnerException.Message.Contains("checksum mismatch"), "wrong error: " + ex.InnerException.Message); }
            Expect(threw, "a zip with a wrong digest was accepted");
        }
        finally { TryDelete(dir); }
    }

    static void UpdateGoodDigest()
    {
        string dir = Temp("updgood");
        try
        {
            Type t = UpdaterType();
            string zip = MakeReleaseZip(dir);
            string digest = Sha(zip).ToLowerInvariant();
            UpdaterField(t, "ApiUrl", UpdateFixture(dir, digest, zip));
            UpdaterField(t, "WorkDir", Path.Combine(dir, "work"));
            object info = t.GetMethod("Check").Invoke(null, null);
            string exe = (string)t.GetMethod("DownloadExe").Invoke(null, new object[] { info, null });
            Expect(File.Exists(exe), "exe not extracted: " + exe);
            Expect(new FileInfo(exe).Length == 4096, "payload length changed");
        }
        finally { TryDelete(dir); }
    }

    /// <summary>
    /// The tiers are the user-facing summary of a 0..1 score; they exist so the log says
    /// "mt=High" instead of a number nobody can calibrate. Thresholds are Lyricify's
    /// (25.2-point scale divided by 25.2) and must stay monotonic.
    /// </summary>
    static void MatchTiers()
    {
        Type tu = asm.GetType("Amc.TextUtil");
        Expect(tu != null, "Amc.TextUtil is not in the exe");
        MethodInfo f = tu.GetMethod("MatchTypeOf", BindingFlags.Public | BindingFlags.Static);
        Expect(f != null, "TextUtil.MatchTypeOf is missing");

        Func<double, string> tier = delegate(double s) { return f.Invoke(null, new object[] { s }).ToString(); };
        Expect(tier(0.05) == "None", "0.05 -> " + tier(0.05));
        Expect(tier(0.15) == "VeryLow", "0.15 -> " + tier(0.15));
        // 8/25.2 = 0.317, 11/25.2 = 0.437, 15/25.2 = 0.595, 17/25.2 = 0.675,
        // 19/25.2 = 0.754, 21/25.2 = 0.833 - each tier is the bucket *at or below* its line.
        Expect(tier(0.30) == "VeryLow", "0.30 -> " + tier(0.30));
        Expect(tier(0.35) == "Low", "0.35 -> " + tier(0.35));
        Expect(tier(0.50) == "Medium", "0.50 -> " + tier(0.50));
        Expect(tier(0.65) == "PrettyHigh", "0.65 -> " + tier(0.65));
        Expect(tier(0.72) == "High", "0.72 -> " + tier(0.72));
        Expect(tier(0.80) == "VeryHigh", "0.80 -> " + tier(0.80));
        Expect(tier(0.85) == "Perfect", "0.85 -> " + tier(0.85));
    }

    /// <summary>
    /// Credit lines are timed lines in a lot of Chinese LRC files, so they used to flash on the
    /// card. The detector must catch the role-word forms and must never eat a sung line.
    /// </summary>
    static void CreditLines()
    {
        Type tu = asm.GetType("Amc.TextUtil");
        MethodInfo f = tu.GetMethod("LooksLikeInfoLine", BindingFlags.Public | BindingFlags.Static);
        Expect(f != null, "TextUtil.LooksLikeInfoLine is missing");

        Func<string, bool> hit = delegate(string s) { return (bool)f.Invoke(null, new object[] { s }); };
        Expect(hit("作词: 方文山"), "a Chinese credit line was not recognised");
        Expect(hit("混音：某某"), "a full-width colon credit line was not recognised");
        Expect(hit("Lyrics by Someone"), "an English credit line was not recognised");
        // Real samples from a QQ lyric sheet (起风了): instrument credit, thanks line, legal note.
        Expect(hit("小提琴：须磨和声 (Wasei Suma)"), "an instrument credit was not recognised");
        Expect(hit("特别支持：中村光雄(Mitsuo Nakamura)"), "a thanks line was not recognised");
        Expect(hit("（未经著作人许可，不得翻唱、翻录或使用）"), "a legal note was not recognised");
        // Duet sheets label who sings the next line; those are tags, not lyrics.
        Expect(hit("银："), "a CJK singer tag was not recognised");
        Expect(hit("Aki:"), "an ASCII singer tag was not recognised");
        Expect(!hit("我爱你"), "a short sung line was eaten");
        Expect(!hit("(Oh, yeah) I still love you"), "a bracketed backing vocal was eaten");
        // The length guard is what protects a sung line that happens to open with a role word;
        // 30 characters is the cut-off, so anything clearly longer must survive.
        Expect(!hit("作词的人已经走了好几条街再也没回来过所以我们不必在意他说的话他也无所谓"), "a long lyric that starts with 作词 was eaten");
    }

    /// <summary>
    /// The album bonus: same title + same album + a compatible running time is the same
    /// recording even when the artist field is a compilation name. It must stay narrow - a
    /// title-only hit with a wrong album still fails.
    /// </summary>
    static void AlbumBonus()
    {
        Type ls = asm.GetType("Amc.LyricsService");
        Type ct = asm.GetType("Amc.LyricsService+Cand") ?? asm.GetType("Amc.Cand");
        Expect(ct != null, "Cand is not in the exe");
        MethodInfo score = ls.GetMethod("Score", BindingFlags.NonPublic | BindingFlags.Static);
        Expect(score != null, "LyricsService.Score is missing");

        Func<string, string, string, double, double, object> cand = delegate(string catName, string catArtist, string catAlbum, double catDur, double queryDur)
        {
            object c = Activator.CreateInstance(ct);
            ct.GetField("Name").SetValue(c, catName);
            ct.GetField("Artist").SetValue(c, catArtist);
            ct.GetField("Album").SetValue(c, catAlbum);
            ct.GetField("Dur").SetValue(c, catDur);
            ct.GetField("InstrName").SetValue(c, false);
            // The query is the song we are playing: always 起风了 / 买辣椒也用券 / 起风了 / 325 s.
            score.Invoke(null, new object[] { "起风了", "买辣椒也用券", queryDur, c, "起风了" });
            return c;
        };

        // Same title, compilation artist, same album, same length -> the bonus should lift it
        // over the 0.80 gate despite the artist mismatch.
        object good = cand("起风了", "Various Artists", "起风了", 325, 325);
        double s1 = (double)ct.GetField("Score").GetValue(good);
        double al1 = (double)ct.GetField("AlbumSim").GetValue(good);
        Expect(al1 > 0.9, "album similarity was not computed (" + al1 + ")");
        Expect(s1 < 0.80, "the artist alone still scored " + s1 + " (the bonus is what should pass it)");

        // The gate itself: the same numbers must clear it only through the album door.
        Type tu = asm.GetType("Amc.TextUtil");
        MethodInfo bonus = tu.GetMethod("AlbumBonus", BindingFlags.Public | BindingFlags.Static);
        Expect(bonus != null, "TextUtil.AlbumBonus is missing");
        Func<double, double, double, bool> gate =
            delegate(double ts, double als, double ds) { return (bool)bonus.Invoke(null, new object[] { ts, als, ds }); };
        Expect(gate(0.98, 1.0, 1.0), "an exact title on the exact album did not open the door");
        Expect(gate(0.98, 1.0, -1), "a missing running time must not close the album door");
        Expect(!gate(0.98, 1.0, 0.4), "a 0.4 duration match must not open the album door");
        Expect(!gate(0.80, 1.0, 1.0), "a loose title must not open the album door");

        // Same title, wrong album -> no bonus, and the weak artist keeps it out.
        object bad = cand("起风了", "Various Artists", "完全不同的专辑", 325, 325);
        double al2 = (double)ct.GetField("AlbumSim").GetValue(bad);
        Expect(al2 < 0.5, "a wrong album still scored " + al2);
        double s2 = (double)ct.GetField("Score").GetValue(bad);
        Expect(s2 < 0.80, "a wrong album still passed the gate (" + s2 + ")");

        // No catalogue album at all -> the score must be identical to the pre-album formula,
        // so old behaviour is untouched for sources that do not name an album.
        object none = cand("起风了", "买辣椒也用券", "", 0, 325);
        object none2 = cand("起风了", "买辣椒也用券", "", 0, 325);
        Expect((double)ct.GetField("Score").GetValue(none) == (double)ct.GetField("Score").GetValue(none2),
            "the score is not deterministic without an album");
    }

    /// <summary>
    /// Beat mode must be an edge detector. A constant bass line has to stay quiet (otherwise the
    /// card would pulse the whole song) and a single jump above the running average has to fire
    /// exactly one pulse.
    /// </summary>
    static void BeatMode()
    {
        Type rt = asm.GetType("Amc.Reactor");
        Expect(rt != null, "Amc.Reactor is not in the exe");
        object r = Activator.CreateInstance(rt);
        Expect(r != null, "Reactors cannot be constructed");
        Action<string, object> set = delegate(string name, object v)
        {
            FieldInfo f = rt.GetField(name);
            Expect(f != null, "field " + name + " is gone");
            f.SetValue(r, v);
        };
        set("On", true);
        set("Beat", true);
        set("Threshold", 0.35);
        set("Release", 0.16);
        set("Attack", 0.008);
        MethodInfo step = rt.GetMethod("StepBeat");
        Expect(step != null, "StepBeat is gone");
        FieldInfo hit = rt.GetField("LastHit");
        Expect(hit != null, "LastHit is gone");

        double dt = 1.0 / 60.0;
        int fires = 0;
        for (int i = 0; i < 180; i++)          // 3 s of steady 0.55
        {
            step.Invoke(r, new object[] { dt, 0.55 });
            if ((bool)hit.GetValue(r)) fires++;
        }
        Expect(fires == 0, "a steady tone fired " + fires + " times");

        step.Invoke(r, new object[] { dt, 0.95 });   // one transient
        Expect((bool)hit.GetValue(r), "a transient did not fire");

        // And the level must have left the floor, or the spring would never move.
        double env = (double)rt.GetProperty("Meter").GetValue(r, null);
        Expect(env > 0.02, "pulse did not raise the envelope (" + env + ")");
    }

    static void LocalImportAndDash()
    {
        Type cfg = asm.GetType("Amc.Config");
        FieldInfo fdir = cfg.GetField("_dir", BindingFlags.NonPublic | BindingFlags.Static);
        Type svc = asm.GetType("Amc.LyricsService");
        MethodInfo imp = svc.GetMethod("ImportLocalFile", BindingFlags.NonPublic | BindingFlags.Static);
        MethodInfo local = svc.GetMethod("TryLocal", BindingFlags.NonPublic | BindingFlags.Static);
        Expect(fdir != null && imp != null && local != null, "local import helpers missing");
        string root = Temp("importlocal");
        string old = (string)fdir.GetValue(null);
        try
        {
            fdir.SetValue(null, root);
            string srcDir = Path.Combine(root, "pick");
            Directory.CreateDirectory(srcDir);
            string src = Path.Combine(srcDir, "whatever.lrc");
            File.WriteAllText(src, "[00:01.00]alpha\n[00:02.00]beta\n[00:03.00]gamma\n", new UTF8Encoding(true));
            object[] a = new object[] { src, "Flying Waters - Rain from the Ground", "Lorien Testard", null };
            Expect((bool)imp.Invoke(null, a), "import failed: " + a[3]);
            string dest = Path.Combine(root, "lrc", "Flying Waters - Rain from the Ground - Lorien Testard.lrc");
            Expect(File.Exists(dest), "imported file missing: " + dest);
            object doc = local.Invoke(null, new object[] { "Flying Waters - Rain from the Ground", "Lorien Testard", 300.0 });
            Expect(doc != null, "a dashed title did not match its own local file");
            File.WriteAllText(Path.Combine(root, "lrc", "쏘리 쏘리 - SUPER JUNIOR.lrc"),
                "[00:01.00]alpha\n[00:02.00]beta\n[00:03.00]gamma\n", new UTF8Encoding(true));
            object kor = local.Invoke(null, new object[] { "쏘리 쏘리", "SUPER JUNIOR", 300.0 });
            Expect(kor != null, "a Korean-only title did not match its own local file");
        }
        finally
        {
            fdir.SetValue(null, old);
            TryDelete(root);
        }
    }

    static void Run(string name, Action test)
    {
        try
        {
            test();
            pass++;
            Console.WriteLine("PASS " + name);
        }
        catch (Exception ex)
        {
            fail++;
            Exception inner = ex is TargetInvocationException && ex.InnerException != null ? ex.InnerException : ex;
            Console.WriteLine("FAIL " + name + " -> " + inner.Message);
            if (Environment.GetEnvironmentVariable("SMOKE_TRACE") == "1" && inner.StackTrace != null)
                Console.WriteLine(inner.StackTrace);
        }
    }

    static object Parse(string lrc, string source)
    {
        Type t = asm.GetType("Amc.LyricsService");
        return t.GetMethod("Parse", new[] { typeof(string), typeof(string) }).Invoke(null, new object[] { lrc, source });
    }

    static object Parse(string lrc, string source, string title, string artist)
    {
        Type t = asm.GetType("Amc.LyricsService");
        return t.GetMethod("Parse", new[] { typeof(string), typeof(string), typeof(string), typeof(string) })
                .Invoke(null, new object[] { lrc, source, title, artist });
    }

    static IList Lines(object doc)
    {
        return (IList)Field(doc, "Lines");
    }

    static string Line(object doc, int i)
    {
        object line = Lines(doc)[i];
        return (string)Field(line, "Text");
    }

    static IList ExtrasAt(object doc, int i)
    {
        return (IList)Field(Lines(doc)[i], "Extras");
    }

    static object Field(object o, string name)
    {
        FieldInfo f = o.GetType().GetField(name, BindingFlags.Public | BindingFlags.Instance);
        if (f == null) throw new Exception("no field " + name + " on " + o.GetType().Name);
        return f.GetValue(o);
    }

    static void CacheCap()
    {
        Type svc = asm.GetType("Amc.LyricsService");
        Type cfg = asm.GetType("Amc.Config");
        FieldInfo dirField = cfg.GetField("_dir", BindingFlags.NonPublic | BindingFlags.Static);
        Expect(dirField != null, "Config._dir is missing");
        object oldDir = dirField.GetValue(null);
        string dir = Temp("cachecap");
        try
        {
            dirField.SetValue(null, dir);
            string cache = Path.Combine(dir, "lyrics");
            string mine = Path.Combine(dir, "lrc");
            Directory.CreateDirectory(cache);
            Directory.CreateDirectory(mine);

            DateTime now = DateTime.UtcNow;
            string a = Path.Combine(cache, "old.lrc");
            string b = Path.Combine(cache, "mid.lrc");
            string c = Path.Combine(cache, "new.lrc");
            Write(a, 600 * 1024, 1); File.SetLastWriteTimeUtc(a, now.AddDays(-3));
            Write(b, 600 * 1024, 2); File.SetLastWriteTimeUtc(b, now.AddDays(-2));
            Write(c, 600 * 1024, 3); File.SetLastWriteTimeUtc(c, now.AddDays(-1));
            string keep = Path.Combine(mine, "mine.lrc");
            File.WriteAllText(keep, "[00:01.00]keep me");

            object conf = Activator.CreateInstance(cfg);
            cfg.GetField("CacheMaxMb").SetValue(conf, 1);
            Expect((long)svc.GetMethod("CacheBytes").Invoke(null, null) == 1800L * 1024L,
                "cache size probe is wrong");

            int removed = (int)svc.GetMethod("EnforceCacheCap").Invoke(null, new object[] { conf });
            Expect(removed == 2, "removed " + removed + " files, expected 2");
            Expect(!File.Exists(a) && !File.Exists(b), "the oldest cache files survived");
            Expect(File.Exists(c), "the newest cache file was deleted");
            Expect(File.Exists(keep), "data\\lrc was touched by the cache cap");
        }
        finally
        {
            dirField.SetValue(null, oldDir);
        }
    }

    static void ColorPickerMath()
    {
        Type p = asm.GetType("Amc.ColorPicker", true);
        System.Reflection.BindingFlags sf = System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static;
        System.Reflection.MethodInfo r2h = p.GetMethod("RgbToHsv", sf);
        System.Reflection.MethodInfo h2r = p.GetMethod("HsvToRgb", sf);
        System.Reflection.MethodInfo parse = p.GetMethod("ParseHex", sf);
        System.Reflection.MethodInfo fmt = p.GetMethod("FormatHex", sf);
        Expect(r2h != null && h2r != null && parse != null && fmt != null, "ColorPicker methods missing");
        double[][] cases = new double[][] {
            new double[] {1,0,0}, new double[] {0,1,0}, new double[] {0,0,1},
            new double[] {0.2,0.6,0.9}, new double[] {0.93,0.95,0.98}, new double[] {0.5,0.5,0.5} };
        for (int i = 0; i < cases.Length; i++)
        {
            object[] a = new object[] { cases[i][0], cases[i][1], cases[i][2], 0.0, 0.0, 0.0 };
            r2h.Invoke(null, a);
            object[] b = new object[] { a[3], a[4], a[5], 0.0, 0.0, 0.0 };
            h2r.Invoke(null, b);
            Expect(Math.Abs((double)b[3] - cases[i][0]) < 0.005, "rgb round-trip r");
            Expect(Math.Abs((double)b[4] - cases[i][1]) < 0.005, "rgb round-trip g");
            Expect(Math.Abs((double)b[5] - cases[i][2]) < 0.005, "rgb round-trip b");
        }
        object[] pa = new object[] { "#FF804020", null };
        Expect((bool)parse.Invoke(null, pa), "8-digit hex parse");
        object c = pa[1];
        Type ct = c.GetType();
        Expect((byte)ct.GetProperty("A").GetValue(c, null) == 0xFF, "hex alpha");
        Expect((byte)ct.GetProperty("R").GetValue(c, null) == 0x80, "hex red");
        Expect((byte)ct.GetProperty("G").GetValue(c, null) == 0x40, "hex green");
        Expect((byte)ct.GetProperty("B").GetValue(c, null) == 0x20, "hex blue");
        Expect((string)fmt.Invoke(null, new object[] { c, true }) == "#FF804020", "format with alpha");
        Expect((string)fmt.Invoke(null, new object[] { c, false }) == "#804020", "format without alpha");
        object[] pb = new object[] { "123456", null };
        Expect((bool)parse.Invoke(null, pb), "6-digit hex parse");
        Expect((byte)pb[1].GetType().GetProperty("A").GetValue(pb[1], null) == 0xFF, "6-digit hex must be opaque");
        Expect(!(bool)parse.Invoke(null, new object[] { "hello", null }), "garbage must not parse");
    }

    static void Expect(bool cond, string message)    {
        if (!cond) throw new Exception(message);
    }

    static string _tempRoot;

    /// <summary>
    /// A writable scratch folder. %TEMP% is the natural choice, but the harness also runs from
    /// inside the workspace, whose processes get a low-integrity token and cannot create files
    /// in %TEMP% (access denied) - so fall back to bin\smoke-tmp next to the build output.
    /// </summary>
    static string TempRoot()
    {
        if (_tempRoot != null) return _tempRoot;
        string env = Environment.GetEnvironmentVariable("LYRICARD_SMOKE_TMP");
        string[] candidates =
        {
            string.IsNullOrEmpty(env) ? null : env,
            Path.Combine(Path.GetTempPath(), "lyricard-smoke"),
            Path.Combine(Directory.GetCurrentDirectory(), "bin", "smoke-tmp"),
            Path.Combine(Path.GetDirectoryName(Path.GetFullPath("bin")), "smoke-tmp")
        };
        foreach (string c in candidates)
        {
            if (string.IsNullOrEmpty(c)) continue;
            try
            {
                Directory.CreateDirectory(c);
                // The folder may exist with an ACL that forbids children (a smoke run from a
                // low-integrity process can leave it that way), so prove it is usable.
                string probe = Path.Combine(c, ".probe-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(probe);
                Directory.Delete(probe, true);
                _tempRoot = c; return c;
            }
            catch { }
        }
        throw new Exception("no writable scratch folder for the smoke tests");
    }

    static string Temp(string tag)
    {
        string dir = Path.Combine(TempRoot(), tag + "-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    static void Write(string path, int size, byte seed)
    {
        byte[] b = new byte[size];
        for (int i = 0; i < size; i++) b[i] = (byte)(seed + (i % 7));
        File.WriteAllBytes(path, b);
    }

    static string Sha(string path)
    {
        using (var sha = System.Security.Cryptography.SHA256.Create())
        using (var fs = File.OpenRead(path))
            return BitConverter.ToString(sha.ComputeHash(fs)).Replace("-", "");
    }

    static void TryDelete(string dir)
    {
        try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { }
    }
}
