using System;
using System.Collections.Generic;
using TaleWorlds.Library;

namespace BannerlordAnimationRender
{
    // One continuous take. Every cut is evaluated against the first real
    // capture frame, independent of scene loading and recording startup.
    internal sealed class GameDirectorFilmCamera
    {
        private readonly GameDirectorFilmPreset _film;
        private readonly Vec3 _attack, _center, _forward, _side;
        private Vec3 _tracking;
        private double _time;
        private int _shotIndex = -1;
        internal int ShotIndex { get { return _shotIndex; } }
        internal Vec3 Position { get; private set; }
        internal Vec3 Target { get; private set; }
        internal float Fov { get; private set; }
        private static Vec3 Point(float[] p) { return new Vec3(p[0], p[1], p[2]); }
        internal GameDirectorFilmCamera(GameDirectorFilmPreset film)
        {
            _film = film ?? throw new ArgumentNullException("film");
            film.Validate();
            _attack = Point(film.Attackers.Position);
            var defend = Point(film.Defenders.Position);
            _center = (_attack + defend) * .5f;
            var direction = new Vec3(defend.x - _attack.x, defend.y - _attack.y, 0);
            direction.Normalize();
            _forward = direction;
            _side = new Vec3(direction.y, -direction.x, 0);
            Sample(0, null);
        }

        // Cache native positions once in the mission logic. Score pairs on
        // managed values and prefer nearby action when distances are similar.
        internal static bool TryTrackingPoint(List<Vec3> attackers, List<Vec3> defenders,
            bool clash, Vec3? previous, out Vec3 point)
        {
            point = Vec3.Zero;
            if (clash && attackers.Count > 0 && defenders.Count > 0)
            {
                float best = float.MaxValue;
                foreach (var a in attackers) foreach (var b in defenders)
                {
                    float score = (a - b).LengthSquared;
                    if (score >= best) continue;
                    // A wide separation used to put the close shot in empty
                    // space. Stay within one metre of the leading attacker,
                    // converging continuously on the midpoint at contact.
                    float blend = score > 4 ? 1f / (float)Math.Sqrt(score) : .5f;
                    var subject = a + (b - a) * blend;
                    if (previous.HasValue) score += .08f * Math.Min(36, (subject - previous.Value).LengthSquared);
                    if (score >= best) continue;
                    point = subject; best = score;
                }
                return best < float.MaxValue;
            }
            var team = attackers.Count > 0 ? attackers : defenders;
            if (team.Count == 0) return false;
            foreach (var p in team) point += p;
            point *= 1f / team.Count;
            return true;
        }

        internal void Sample(double elapsed, Vec3? liveFocus)
        {
            if (double.IsNaN(elapsed) || double.IsInfinity(elapsed)) throw new ArgumentException("镜头时间无效。");
            double fraction;
            int index = _film.ShotAt(elapsed, out fraction);
            var shot = _film.Shots[index];
            bool cut = index != _shotIndex || elapsed < _time;
            float a = (float)(fraction * fraction * (3 - 2 * fraction));
            float blend = cut ? 1 : (float)(1 - Math.Exp(-Math.Max(0, elapsed - _time) * (shot.Kind == "follow" ? 7 : 3)));
            _time = elapsed; _shotIndex = index;
            Fov = shot.Fov;
            if (shot.Kind == "wide")
            {
                if (shot.From != null)
                {
                    Position = Point(shot.From) * (1 - a) + Point(shot.To) * a;
                    Target = Point(shot.LookAt);
                }
                else
                {
                    Position = _center - _forward * (shot.Distance * (1 - .15f * a)) +
                        _side * shot.Side + Vec3.Up * (shot.Height * (1 - .08f * a));
                    Target = _center + Vec3.Up * 1.25f;
                }
                return;
            }
            // The tracking point has no dependence on a particular agent ID.
            // Hold the last pose if the final group disappears mid-shot.
            if (cut) _tracking = liveFocus ?? _attack;
            else if (liveFocus.HasValue) _tracking += (liveFocus.Value - _tracking) * blend;
            if (shot.Kind == "follow")
            {
                Position = _tracking - _forward * shot.Distance + _side * shot.Side + Vec3.Up * shot.Height;
                Target = _tracking + _forward * 1.7f + Vec3.Up * 1.35f;
            }
            else
            {
                // A short, eased truck and rise on the same side of the line.
                Position = _tracking + _side * shot.Distance + _forward * (shot.Side * (2 * a - 1))
                    + Vec3.Up * (shot.Height + .85f * a);
                Target = _tracking + Vec3.Up * 1.25f;
            }
        }
    }
}
