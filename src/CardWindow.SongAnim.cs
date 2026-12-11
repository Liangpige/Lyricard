// ---------------------------------------------------------------------------
// CardWindow.SongAnim.cs
//
// 「换歌动效」：换歌的一瞬间让几个模块各自入场，而不是整卡重来。
//
// 分三项（各有开关，总开关关掉就全不动）：
//   · 标题上滑淡入 —— 新标题从下面 12 px 滑上来、同时淡入；
//   · 封面缩放淡入 —— 封面从 0.94 放大回 1、同时淡入；
//   · 歌词淡入 —— 新歌词从下面 8 px 滑上来、同时淡入。
//
// 为什么标题要单独一条 TranslateTransform：`_reactorTitleShift` 由律动矩阵每帧
// 覆写，直接给它起动画会被下一帧盖掉（同理封面用的是 `_artScale`，它只被鼠标
// 悬停用，不参与矩阵）。所以标题在 Build 里挂成 TransformGroup，两条互不干扰。
//
// 触发点只有一个：TickBody 里 `trackKey != _trackKey` 的那个真换歌分支。
// 标题抖动（settle）不会走到这里，所以不会出现「播放中卡片自己入场」。
// ---------------------------------------------------------------------------

using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Amc
{
    public partial class CardWindow : Window
    {
        /// <summary>
        /// Runs the per-module entry for a new track. Safe to call when the feature is
        /// off (it does nothing) or before the window is built.
        /// </summary>
        public void PlaySongChangeAnim()
        {
            if (_cfg == null || !_cfg.AnimSongChange) return;

            if (_cfg.AnimTitleSlide && _hostTitle != null && _songTitleShift != null)
            {
                _hostTitle.Opacity = 0.0;
                Animate(_hostTitle, 1.0, 240);
                var slide = new DoubleAnimation(12, 0, TimeSpan.FromMilliseconds(260));
                slide.EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut };
                _songTitleShift.BeginAnimation(TranslateTransform.YProperty, slide);

                // The artist module is a different TextBlock when it isn't riding on the
                // title line; fade it too or it would pop in fully opaque next to the title.
                if (_hostArtist != null && _hostArtist.Visibility == Visibility.Visible)
                {
                    _hostArtist.Opacity = 0.0;
                    Animate(_hostArtist, 1.0, 240);
                }
            }

            if (_cfg.AnimCoverFade && _artHost != null)
            {
                _artHost.Opacity = 0.0;
                Animate(_artHost, 1.0, 260);

                if (_artScale != null)
                {
                    var grow = new DoubleAnimation(0.94, 1.0, TimeSpan.FromMilliseconds(280));
                    grow.EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut };
                    _artScale.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
                    _artScale.BeginAnimation(ScaleTransform.ScaleYProperty, grow);
                }
            }

            LyricsService.Log("song anim title=" + _cfg.AnimTitleSlide.ToString()
                + " cover=" + _cfg.AnimCoverFade.ToString()
                + " lyric=" + _cfg.AnimLyricFade.ToString());

            if (_cfg.AnimLyricFade && _lyric != null && _lyricShift != null)
            {
                _lyric.Opacity = 0.0;
                Animate(_lyric, 1.0, 280);
                var slide = new DoubleAnimation(8, 0, TimeSpan.FromMilliseconds(300));
                slide.EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut };
                _lyricShift.BeginAnimation(TranslateTransform.YProperty, slide);
            }
        }
    }
}
