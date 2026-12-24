using System.Numerics;

namespace Viewwor;

/// <summary>
/// Composes the slow-motion shots. Rather than one fixed camera placement per defence (which filmed men from behind,
/// through crates and over bystanders' shoulders - rendered and checked frame by frame), it scores a ring of camera
/// positions round the two fighters, once when the shot starts, for:
///   - a clear line of sight to Arjun's head, chest and hips and to the attacker (no other body, no crate, and not
///     the attacker's own arm across Arjun's face);
///   - no one standing in the foreground (a bystander near the lens fills half the frame);
///   - Arjun seen from the front or three-quarters, not from behind;
///   - the angle the moment wants: three-quarter front for a defence, side-on for a counter's blow, low (chest
///     height) for weight; and the same side of the line as the shot before it (the 180-degree rule), so a cut does
///     not flip who is on which side of the screen;
///   - staying inside the yard without being pushed by its walls.
/// The lens is then set so the two of them fill the frame from about the waist up.
/// </summary>
public partial class Game
{
    public readonly record struct Shot(Vector3 Cam, Vector3 Look, float Fov, float Side, float Score);

    public enum ShotStyle { Defence, Counter }

    public Shot ComposeShot(Fighter h, Fighter t, ShotStyle style, float sideHint)
    {
        var a = t ?? h;
        var axis = t != null ? U.Flat(h.Pos - t.Pos) : -h.Fwd;          // attacker -> Arjun
        axis = axis.LengthSquared() > 0.01f ? Vector3.Normalize(axis) : -h.Fwd;
        var perp = new Vector3(axis.Z, 0, -axis.X);
        var mid = (h.Pos + a.Pos) * 0.5f;
        float sep = U.FlatDist(h.Pos, a.Pos);
        var hHead = h.HeadPos; var aHead = a.HeadPos;
        var look = Vector3.Lerp(aHead, hHead, 0.55f) - new Vector3(0, 0.2f, 0);
        // where the eye must reach, and how much each counts
        var pts = new (Vector3 p, float w, Fighter owner)[]
        {
            (hHead, 6, h), (h.Pos + new Vector3(0, 1.25f * h.Scale, 0), 4, h), (h.Pos + new Vector3(0, 0.9f * h.Scale, 0), 2, h),
            (aHead, 3, a), (a.Pos + new Vector3(0, 1.2f * a.Scale, 0), 2, a),
        };
        float[] thetas = style == ShotStyle.Defence ? new[] { -80f, -65f, -50f, -35f, -20f, -5f, 10f, 30f } : new[] { -45f, -32f, -20f, -10f, 0f, 12f };
        float[] dists = style == ShotStyle.Defence ? new[] { 3.0f, 3.6f, 4.3f } : new[] { 2.8f, 3.3f, 3.9f };
        float[] heights = style == ShotStyle.Defence ? new[] { 1.05f, 1.3f, 1.6f, 2.3f } : new[] { 0.9f, 1.15f, 1.45f, 2.2f };
        float thetaPref = style == ShotStyle.Defence ? -30 : -12, distPref = style == ShotStyle.Defence ? 3.6f : 3.2f, hPref = style == ShotStyle.Defence ? 1.3f : 1.1f;
        Shot best = default; float bestScore = float.MaxValue;
        foreach (float side in new[] { sideHint == 0 ? 1f : sideHint, sideHint == 0 ? -1f : -sideHint })
            foreach (var th in thetas)
                foreach (var d in dists)
                    foreach (var y in heights)
                    {
                        float r = th * MathF.PI / 180;
                        // theta 0 = side-on; negative = round toward the attacker's side (Arjun's face toward the lens)
                        var dir = perp * side * MathF.Cos(r) + axis * MathF.Sin(r);
                        var cam = mid + dir * (d + sep * 0.25f) + new Vector3(0, y, 0);
                        var kept = cam; KeepCamInside(ref kept);
                        float s = (kept - cam).Length() * 3;
                        cam = kept;
                        foreach (var (p, w, owner) in pts)
                            if (Blocked(cam, p, h, t, owner)) s += w;
                        // a bystander or a crate in the foreground
                        var fwd = Vector3.Normalize(look - cam); float lookDist = (look - cam).Length();
                        foreach (var f in Fighters)
                        {
                            if (f == h || f == t || f.Removed) continue;
                            var to = f.Pos + new Vector3(0, (f.IsDowned || f.State == FState.KO ? 0.25f : 1.1f) * f.Scale, 0) - cam;
                            float along = Vector3.Dot(to, fwd);
                            if (along < 0.2f || along > lookDist) continue;
                            float off = (to - fwd * along).Length() / along;          // tan of the angle off the centre
                            if (off < 0.42f) s += (f.IsDowned || f.State == FState.KO ? 1.6f : 3f) * (1 - along / lookDist) * (1 - off / 0.42f) * 2;
                        }
                        // a crate or a machine in the foreground: any corner of its top in the frame, nearer than them
                        var right = U.Norm(Vector3.Cross(fwd, Vector3.UnitY)); var upv = Vector3.Cross(right, fwd);
                        foreach (var pr in Arena.Props)
                        {
                            if (!pr.Collides) continue;
                            float top = pr.Pos.Y + pr.Size.Y, worstIn = 0;
                            for (int cx = -1; cx <= 1; cx += 2)
                                for (int cz = -1; cz <= 1; cz += 2)
                                {
                                    var to = new Vector3(pr.Pos.X + cx * pr.HX, top, pr.Pos.Z + cz * pr.HZ) - cam;
                                    float along = Vector3.Dot(to, fwd);
                                    if (along < 0.15f || along > lookDist - 0.3f) continue;
                                    float hx = MathF.Abs(Vector3.Dot(to, right)) / along, vy = Vector3.Dot(to, upv) / along;
                                    if (hx < 0.62f && vy > -0.36f) worstIn = MathF.Max(worstIn, (1 - along / lookDist) * (1 - hx / 0.62f + 0.3f));
                                }
                            s += worstIn * 5;
                        }
                        // Arjun from the front, not the back
                        // he faces his man in these moments, whatever his body turned to a frame ago
                        float face = Vector3.Dot(U.Norm(h.Fwd * 0.4f - axis), U.Norm(U.Flat(cam - h.Pos)));
                        s += MathF.Max(0, 0.25f - face) * 3;
                        // the wanted angle, distance, height, and the same side as before
                        s += MathF.Abs(th - thetaPref) * 0.012f + MathF.Abs(d - distPref) * 0.4f + MathF.Abs(y - hPref) * 0.8f;
                        if (sideHint != 0 && side != sideHint) s += 1.5f;
                        if (s < bestScore)
                        {
                            bestScore = s;
                            // the lens: the pair and a margin across the frame (16:9), from the waist up
                            float D = (look - cam).Length();
                            float hfov = 2 * MathF.Atan((sep + 1.9f) * 0.5f / D);
                            float vfov = 2 * MathF.Atan(MathF.Tan(hfov / 2) / 1.78f) * 180 / MathF.PI;
                            best = new Shot(cam, look, Math.Clamp(vfov * 1.4f, 34, 50), side, s);
                        }
                    }
        return best;
    }

    /// <summary>Whether the line from the camera to a point is cut by another body, the attacker's arm or a prop.</summary>
    bool Blocked(Vector3 cam, Vector3 p, Fighter h, Fighter t, Fighter owner)
    {
        foreach (var f in Fighters)
        {
            if (f == owner || f.Removed) continue;
            bool low = f.IsDowned || f.State == FState.KO;
            float top = f.Pos.Y + (low ? 0.45f : 1.9f) * f.Scale;
            float rad = (f == h || f == t ? 0.36f : 0.68f) * f.Scale;      // a man's shoulders and arms, not his spine     // the two fighters: their bodies and arms
            for (int i = 1; i < 16; i++)
            {
                var q = Vector3.Lerp(cam, p, i / 16f);
                if (q.Y < f.Pos.Y || q.Y > top) continue;
                if (U.FlatDist(q, f.Pos) < rad) return true;
            }
        }
        for (int i = 1; i < 20; i++)
        {
            var q = Vector3.Lerp(cam, p, i / 20f);
            foreach (var (mn, mx) in Rig.PropBoxes)
                if (q.X > mn.X && q.X < mx.X && q.Y > mn.Y && q.Y < mx.Y && q.Z > mn.Z && q.Z < mx.Z) return true;
        }
        return false;
    }
}
