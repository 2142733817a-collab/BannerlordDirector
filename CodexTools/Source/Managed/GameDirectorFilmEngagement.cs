using System;

namespace BannerlordAnimationRender
{
    [Flags]
    internal enum FilmMotion
    {
        None = 0, Guide = 1, Release = 2, Contact = 4, Refresh = 8
    }

    // Report what actually happened in the take. A trigger firing or two
    // actors getting close is not by itself evidence of a hit.
    internal sealed class GameDirectorFilmEngagement
    {
        private const float ContactRange = 4.5f;
        private const double StallSeconds = 1.25, GuideSeconds = 4.5;
        private readonly bool _shouldAdvance;
        private float _lastGap = float.PositiveInfinity;
        private double _lastProgress, _guideSince, _contactAt;
        private bool _guiding, _refreshed;
        internal double NextCheck { get; private set; }
        internal int Assists { get; private set; }
        internal int Hits { get; private set; }
        internal float Closest { get; private set; } = float.PositiveInfinity;
        internal bool Reached { get; private set; }
        internal bool MovedCloser { get; private set; }

        internal GameDirectorFilmEngagement(bool shouldAdvance) { _shouldAdvance = shouldAdvance; }
        internal void Hit() { Hits++; }
        internal FilmMotion Observe(double elapsed, float gap)
        {
            if (double.IsNaN(elapsed) || double.IsInfinity(elapsed) || elapsed < NextCheck) return FilmMotion.None;
            NextCheck = elapsed + .25;
            if (!(gap >= 0 && gap < float.PositiveInfinity)) return Release();
            Closest = Math.Min(Closest, gap);
            if (gap <= ContactRange)
            {
                if (!Reached)
                {
                    Reached = true;
                    _contactAt = elapsed;
                    return Release() | FilmMotion.Contact;
                }
                if (!_refreshed && Hits == 0 && elapsed - _contactAt >= 1.5)
                {
                    _refreshed = true;
                    return FilmMotion.Refresh;
                }
            }
            if (Reached || !_shouldAdvance) return FilmMotion.None;
            if (float.IsPositiveInfinity(_lastGap) || gap < _lastGap - .4f)
            {
                if (!float.IsPositiveInfinity(_lastGap)) MovedCloser = true;
                _lastGap = gap;
                _lastProgress = elapsed;
            }
            if (_guiding)
            {
                if (elapsed - _guideSince < GuideSeconds) return FilmMotion.None;
                _lastProgress = elapsed;
                return Release();
            }
            if (elapsed - _lastProgress < StallSeconds || Assists >= 2) return FilmMotion.None;
            _guideSince = _lastProgress = elapsed;
            Assists++;
            _guiding = true;
            return FilmMotion.Guide;
        }

        private FilmMotion Release()
        {
            if (!_guiding) return FilmMotion.None;
            _guiding = false;
            return FilmMotion.Release;
        }

        internal string Note
        {
            get
            {
                if (Hits > 0) return "双方已交战，记录到 " + Hits + " 次有效命中。";
                if (Reached) return "双方已接近，未检测到有效命中。";
                if (!_shouldAdvance) return "双方都设为防守，未检测到有效命中。";
                if (MovedCloser) return "双方有靠近，结束前未检测到有效命中。";
                return "未检测到双方接近。请重新布阵后再拍。";
            }
        }
    }
}
