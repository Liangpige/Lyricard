// ---------------------------------------------------------------------------
// MainWindow.cs
//
/// The control panel (640x480, four pages: home / look / lyrics / about) plus the
/// hand-rolled WPF widgets and motion primitives the rest of the UI shares. No XAML,
/// no third-party toolkit -- every control here is built in code.
// ---------------------------------------------------------------------------
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Markup;
using System.Windows.Shapes;
using System.Threading;
using System.Windows.Threading;

namespace Amc
{
    public partial class MainWindow
    {

        /// <summary>
        /// Behaviour switches that are not about how the card looks: how the mouse reaches it, what
        /// the wheel does, and whether a fullscreen window pushes it aside. Moved off the home page
        /// so that page is about the app talking to players, not about tinkering.
        /// </summary>
        UIElement SettingsPage()
        {
            var box = new StackPanel();
            if (SOn("sec.general")) GeneralStop(box);
            else CompatStop(box);
            _lookBox = box;
            BuildRail();
            return box;
        }

        /// <summary>常规: how the card reacts to the mouse and to a full-screen window.</summary>
        void GeneralStop(StackPanel box)
        {


            // click-through: how the mouse reaches the card. Turning it on makes the card
            // transparent to the mouse; the tray menu and this page stay clickable to turn it
            // back off.
            box.Children.Add(Section(Strings.T("page.settings.clickthrough")));
            box.Children.Add(Segmented(new string[] { Strings.T("ct.off"), Strings.T("ct.full"), Strings.T("ct.transport") },
                ClickThroughIndex(), delegate(int i)
                {
                    _card.SetClickThrough(ClickThroughModes[i]);
                    RebuildAll();
                }));
            box.Children.Add(Hint(Strings.T("ct.hint")));

            // The wheel is the card's only silent control: without a switch nobody discovers that
            // it scales, and people who expect it to change volume think it is broken.
            box.Children.Add(Section(Strings.T("page.settings.wheel")));
            box.Children.Add(Segmented(new string[]
                {
                    Strings.T("wheel.scale"), Strings.T("wheel.volume"), Strings.T("wheel.off")
                }, WheelIndex(), delegate(int idx)
                {
                    _cfg.WheelAction = WheelModes[idx];
                    _cfg.Save();
                    LyricsService.Log("wheel -> " + _cfg.WheelAction);
                    RebuildAll();
                }));
            box.Children.Add(Hint(Strings.T("page.settings.wheel.hint")));

            // Hide rules are separate behaviours: each gets its own group so the
            // fullscreen switch is not filed under the wheel heading.
            box.Children.Add(Section(Strings.T("page.settings.fullscreen")));
            box.Children.Add(Row(Strings.T("lbl.hideFullscreen"),
                Toggle(_cfg.HideFullscreen, delegate(bool v)
                {
                    _cfg.HideFullscreen = v;
                    _card.HideFullscreen = v;
                    _cfg.Save();
                    RebuildAll();
                })));
            box.Children.Add(Hint(Strings.T("page.settings.fullscreen.hint")));

            box.Children.Add(Section(Strings.T("page.settings.pausehide")));
            box.Children.Add(Row(Strings.T("lbl.hidePaused"),
                Toggle(_cfg.HidePaused, delegate(bool v)
                {
                    _cfg.HidePaused = v;
                    _cfg.Save();
                    LyricsService.Log("hide paused -> " + (v ? "on" : "off"));
                    RebuildAll();
                })));
            box.Children.Add(Hint(Strings.T("page.settings.pausehide.hint")));
        }

        /// <summary>兼容: the optional compatibility paths for players whose own data is thin.</summary>
        void CompatStop(StackPanel box)
        {
            // TTML first: the AMLL database is keyed by the NetEase id we already have, so a hit
            // costs one fetch and gives the lyric page word-level timing without any plugin.
            box.Children.Add(Section(Strings.T("page.settings.ttml")));
            bool ttmlForced = _cfg.LyricScroll;
            box.Children.Add(Row(Strings.T("lbl.ttml"),
                Toggle(ttmlForced || _cfg.TtmlLyrics, delegate(bool v)
                {
                    _cfg.TtmlLyrics = v;
                    TtmlSource.Enabled = v || _cfg.LyricScroll;
                    _cfg.Save();
                    LyricsService.Log("ttml lyrics -> " + (v ? "on" : "off"));
                    RebuildAll();
                }, !ttmlForced)));
            if (ttmlForced) box.Children.Add(Hint(Strings.T("ttml.forced")));
            box.Children.Add(Hint(Strings.F("ttml.hint", TtmlSource.CachedCountCached())));

            // Audio-assisted sync: hold a line until the voice actually starts. Off by default --
            // it can only worsen a lyric whose timing is already right, and it guesses from the
            // mix, not from a stem.
            box.Children.Add(Section(Strings.T("page.settings.agate")));
            box.Children.Add(Row(Strings.T("lbl.agate"),
                Toggle(_cfg.AudioGate, delegate(bool v)
                {
                    _cfg.AudioGate = v;
                    AudioVoice.GateEnabled = v;
                    if (v)
                    {
                        AudioVoice.ProbeEnabled = true;
                        AudioVoice.Start();
                    }
                    _cfg.Save();
                    LyricsService.Log("audio gate -> " + (v ? "on" : "off"));
                    RebuildAll();
                })));
            box.Children.Add(Hint(Strings.T("agate.hint")));

            // Optional accurate clock: a CEF player with its debug port open answers with its own
            // media element position. Off by default — an open debug port is a local backdoor.
            box.Children.Add(Section(Strings.T("page.settings.cdp")));
            box.Children.Add(Row(Strings.T("lbl.cdp"),
                Toggle(_cfg.CdpProgress, delegate(bool v)
                {
                    _cfg.CdpProgress = v;
                    CdpBridge.Reset();
                    CdpBridge.Enabled = v;
                    CdpBridge.Apply();
                    _cfg.Save();
                    LyricsService.Log("cdp progress -> " + (v ? "on" : "off"));
                    RebuildAll();
                })));
            box.Children.Add(Hint(Strings.F("cdp.hint", "--remote-debugging-port=" + _cfg.CdpPort)));
            string cdpState = CdpBridge.StatusText();
            if (!string.Equals(cdpState, "off", StringComparison.Ordinal))
                box.Children.Add(Hint(cdpState));

            // Read-only: which injector/plugins the player already carries, so "install InfLink"
            // is advice we can check instead of a guess.
            box.Children.Add(Section(Strings.T("page.settings.plugins")));
            box.Children.Add(Hint(NcmPlugins.Describe()));

        }

        /// <summary>True when the given rail stop is the page being built.</summary>
        bool On(string key) { return _lookPage == key; }

        /// <summary>True when the given settings stop is the page being built.</summary>
        bool SOn(string key) { return _settingsPage == key; }

    }
}
