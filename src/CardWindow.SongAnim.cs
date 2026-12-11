// ---------------------------------------------------------------------------
// CardWindow.SongAnim.cs
//
// 「换歌动效」：换歌时让几个模块各自入场，而不是整卡重来。
//
// 关键点（2026-12-11 用户反馈「不跟手，名字/封面变了之后动画才出现」后重做）：
// 动画必须挂在**内容真正落地的那一刻**，不能挂在 `trackKey` 变化的那个 tick 上 ——
// 那里离真正换标题还有 ~900 ms 的 settle/等待窗口，动画早就播完了，用户看到的是
// 「先变内容、再过一会儿莫名其妙淡一下」。
//
//   标题 —— `Tick` 里 `np.Key != _titleKey`（`_runTitle.Text` 刚被改写）之后；
//   封面 —— `Cover.ApplyArt` 里新画笔已经赋给 `_artEllipse` 之后；
//   歌词 —— 跟着标题同一刻（此刻屏上就是这首歌的 Waiting / 首行）。
//
// 三个开关各自独立，总开关 `AnimSongChange` 关掉就全不动。
//
// 为什么标题要单独一条 TranslateTransform：`_reactorTitleShift` 由律动矩阵每帧
// 覆写，直接给它起动画会被下一帧盖掉；封面用的是只给鼠标悬停用的 `_artScale`。
// ---------------------------------------------------------------------------

using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Amc
{
    public partial class CardWindow
    {
        bool AnimWanted() { return _cfg != null && _cfg.AnimSongChange; }

        /// <summary>Title slides in from 12 px below. The opacity fade itself is the
        /// pre-existing `FadeIn(_title, 320)` on every title change; this adds the motion.</summary>
        void PlayTitleIn()
        {
            if (!AnimWanted() || !_cfg.AnimTitleSlide) return;
            if (_hostTitle == null || _songTitleShift == null) return;
            var slide = new DoubleAnimation(12, 0, TimeSpan.FromMilliseconds(260));
            slide.EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut };
            _songTitleShift.BeginAnimation(TranslateTransform.YProperty, slide);

            // Standalone artist module is a different TextBlock; fade it with the title or it
            // would pop in fully opaque next to a fading title.
            if (_hostArtist != null && _hostArtist.Visibility == Visibility.Visible)
            {
                _hostArtist.Opacity = 0.0;
                Animate(_hostArtist, 1.0, 240);
            }
        }

        /// <summary>Cover grows from 0.94 and fades in — called right after the new bitmap is
        /// assigned, so the motion lands with the picture instead of after it.</summary>
        DateTime _coverAnimAt = DateTime.MinValue;

        bool PlayCoverIn()
        {
            if (!AnimWanted() || !_cfg.AnimCoverFade) return false;
            if (_artHost == null) return false;
            // A track's artwork can be applied two or three times in quick succession (decoded,
            // then re-decoded with the tuned version). Restarting the grow each time reads as a
            // stutter, so one animation per ~half second is enough.
            if ((DateTime.Now - _coverAnimAt).TotalMilliseconds < 500) return false;
            _coverAnimAt = DateTime.Now;
            _artHost.Opacity = 0.0;
            Animate(_artHost, 1.0, 260);
            if (_artScale == null) return true;
            var grow = new DoubleAnimation(0.94, 1.0, TimeSpan.FromMilliseconds(280));
            grow.EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut };
            _artScale.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
            _artScale.BeginAnimation(ScaleTransform.ScaleYProperty, grow);
            return true;
        }

        /// <summary>Lyric (or its "waiting" notice) fades in with a short slide.</summary>
        void PlayLyricIn()
        {
            if (!AnimWanted() || !_cfg.AnimLyricFade) return;
            if (_lyric == null || _lyricShift == null) return;
            _lyric.Opacity = 0.0;
            Animate(_lyric, 1.0, 280);
            var slide = new DoubleAnimation(8, 0, TimeSpan.FromMilliseconds(300));
            slide.EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut };
            _lyricShift.BeginAnimation(TranslateTransform.YProperty, slide);
        }

        /// <summary>Log helper so a support log shows what actually fired (and when).</summary>
        void LogSongAnim(string part)
        {
            LyricsService.Log("song anim " + part
                + " title=" + (_cfg != null && _cfg.AnimTitleSlide)
                + " cover=" + (_cfg != null && _cfg.AnimCoverFade)
                + " lyric=" + (_cfg != null && _cfg.AnimLyricFade));
        }
    }
}
