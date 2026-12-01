using System;
using UnityEngine;

namespace Reachoreo
{
    /// <summary>
    /// What a dancing person is doing right now, in terms any robot can use, whatever its body: arm angles a
    /// humanoid (Sprout) can copy joint by joint, and the move's shape (hands up, reach, hands together, turn, bob,
    /// sway, energy) for robots built differently (Stretch's lift and telescoping arm, gitamini's two wheels).
    /// Arm and leg values use Sprout's joint convention (radians, see SproutRig) and are already mirrored for a
    /// robot facing the dancer: the dancer's right arm becomes the robot's left, like a mirror.
    /// </summary>
    public struct DanceFeatures
    {
        public float lPitch, lRoll, lElbow, rPitch, rRoll, rElbow;   // robot's own left / right arm
        public float lHip, lKnee, rHip, rKnee; public bool legs;      // robot's own left / right leg
        public float waist;        // bow forward (+)
        public float twist;        // hips turning against the dance's facing, short-term (+ = robot's left)
        public float neckYaw, neckPitch;
        public float up01;         // highest hand: 0 at the hips, 1 above the head
        public float reach01;      // how far the hands reach out from the body
        public float together01;   // 1 = hands together (a clap)
        public float wide01;       // 1 = arms spread wide
        public float energy;       // hand speed, m/s (smoothed)
        public float heading;      // full turns of the whole body (radians, unwrapped, + = robot's left)
        public float bob;          // how far the hips are below standing height (m)
        public float side;         // hips moved sideways from the spot (m, + = robot's left)
        public float forward;      // hips moved toward the robot (m)
    }

    /// <summary>
    /// Reads DanceFeatures from a humanoid body, given a way to find its joints (the Mixamo coach's animator, or
    /// the player's body tracking). 'reference' is the spot the dancer dances on; its +Z is the dancer's front.
    /// </summary>
    public class DanceSense
    {
        public enum Bone { Hips, Chest, Head, LUpperArm, LLowerArm, LHand, RUpperArm, RLowerArm, RHand, LUpperLeg, LLowerLeg, LFoot, RUpperLeg, RLowerLeg, RFoot }

        readonly Func<Bone, Transform> find;
        readonly Func<Transform> reference;
        public bool mirror = true;            // the robot faces the dancer
        float standHipY = float.NaN, lastHeading, unwrapped, slowHeading, energy;
        Vector3? lPrev, rPrev; bool first = true;
        public DanceFeatures Now;
        public bool Valid { get; private set; }

        public DanceSense(Func<Bone, Transform> find, Func<Transform> reference) { this.find = find; this.reference = reference; }

        public static Func<Bone, Transform> FromAnimator(Animator a) => b =>
        {
            if (a == null) return null;
            return a.GetBoneTransform(b switch
            {
                Bone.Hips => HumanBodyBones.Hips, Bone.Chest => HumanBodyBones.Chest, Bone.Head => HumanBodyBones.Head,
                Bone.LUpperArm => HumanBodyBones.LeftUpperArm, Bone.LLowerArm => HumanBodyBones.LeftLowerArm, Bone.LHand => HumanBodyBones.LeftHand,
                Bone.RUpperArm => HumanBodyBones.RightUpperArm, Bone.RLowerArm => HumanBodyBones.RightLowerArm, Bone.RHand => HumanBodyBones.RightHand,
                Bone.LUpperLeg => HumanBodyBones.LeftUpperLeg, Bone.LLowerLeg => HumanBodyBones.LeftLowerLeg, Bone.LFoot => HumanBodyBones.LeftFoot,
                Bone.RUpperLeg => HumanBodyBones.RightUpperLeg, Bone.RLowerLeg => HumanBodyBones.RightLowerLeg, _ => HumanBodyBones.RightFoot,
            });
        };

        /// <summary>The player's body (body tracking, or the simulated player). Legs come only from full-body tracking.</summary>
        public static Func<Bone, Transform> FromPlayer(PerformanceDirector d) => b =>
        {
            string id = b switch
            {
                Bone.Hips => "FullBody_Hips", Bone.Chest => "FullBody_Chest", Bone.Head => "FullBody_Head",
                Bone.LUpperArm => "FullBody_LeftArmUpper", Bone.LLowerArm => "FullBody_LeftArmLower", Bone.LHand => "FullBody_LeftHandWrist",
                Bone.RUpperArm => "FullBody_RightArmUpper", Bone.RLowerArm => "FullBody_RightArmLower", Bone.RHand => "FullBody_RightHandWrist",
                _ => null,
            };
            if (id == null || d == null) return null;
            try { return d.Bone(id); } catch { return null; }
        };

        public void Reset() { first = true; standHipY = float.NaN; lPrev = rPrev = null; energy = 0f; Valid = false; }

        public bool Sample(float dt)
        {
            Transform hips = find(Bone.Hips), chest = find(Bone.Chest), head = find(Bone.Head);
            Transform lua = find(Bone.LUpperArm), lla = find(Bone.LLowerArm), lh = find(Bone.LHand);
            Transform rua = find(Bone.RUpperArm), rla = find(Bone.RLowerArm), rh = find(Bone.RHand);
            var refT = reference();
            if (hips == null || lua == null || rua == null || lla == null || rla == null || lh == null || rh == null || refT == null) { Valid = false; return false; }
            if (chest == null) chest = hips;

            Vector3 up = Vector3.up;
            // The dancer's own frame, from the shoulders (torso) and the hips.
            Vector3 sr = Vector3.ProjectOnPlane(rua.position - lua.position, up); if (sr.sqrMagnitude < 1e-6f) sr = refT.right;
            sr.Normalize();
            Vector3 sf = Vector3.Cross(sr, up);
            Transform lul = find(Bone.LUpperLeg), rul = find(Bone.RUpperLeg);
            Vector3 hr = lul != null && rul != null ? Vector3.ProjectOnPlane(rul.position - lul.position, up) : sr;
            if (hr.sqrMagnitude < 1e-6f) hr = sr;
            hr.Normalize();
            Vector3 hf = Vector3.Cross(hr, up);

            var f = new DanceFeatures();
            float armLen = Mathf.Max(0.2f, (lla.position - lua.position).magnitude + (lh.position - lla.position).magnitude);

            // Arms, in the torso's frame: x = out to that arm's side, y = up, z = forward.
            void Arm(Transform ua, Transform la, Transform hand, float outSign, out float pitch, out float roll, out float elbow)
            {
                Vector3 d = (la.position - ua.position).normalized;
                Vector3 l = new Vector3(Vector3.Dot(d, sr) * outSign, Vector3.Dot(d, up), Vector3.Dot(d, sf));
                pitch = Mathf.Atan2(l.z, -l.y);                                  // 0 = hanging down, pi/2 = forward, pi = up
                if (pitch < -1.0f) pitch += 2f * Mathf.PI;                        // reaching back over the head: keep it continuous
                roll = Mathf.Asin(Mathf.Clamp(l.x, -1f, 1f));                     // out to the side
                Vector3 e = (hand.position - la.position).normalized;
                elbow = Mathf.Acos(Mathf.Clamp(Vector3.Dot(d, e), -1f, 1f));
            }
            Arm(lua, lla, lh, -1f, out float dlp, out float dlr, out float dle);   // the dancer's left arm
            Arm(rua, rla, rh, 1f, out float drp, out float drr, out float dre);
            if (mirror) { f.lPitch = drp; f.lRoll = drr; f.lElbow = dre; f.rPitch = dlp; f.rRoll = dlr; f.rElbow = dle; }
            else { f.lPitch = dlp; f.lRoll = dlr; f.lElbow = dle; f.rPitch = drp; f.rRoll = drr; f.rElbow = dre; }

            // Legs (when the body has them): hip swing forward and knee bend.
            Transform lll = find(Bone.LLowerLeg), lft = find(Bone.LFoot), rll = find(Bone.RLowerLeg), rft = find(Bone.RFoot);
            if (lul != null && lll != null && lft != null && rul != null && rll != null && rft != null)
            {
                void Leg(Transform ul, Transform ll, Transform ft, out float hip, out float knee)
                {
                    Vector3 th = (ll.position - ul.position).normalized, sh = (ft.position - ll.position).normalized;
                    hip = Mathf.Atan2(Vector3.Dot(th, hf), -Vector3.Dot(th, up));
                    knee = Mathf.Acos(Mathf.Clamp(Vector3.Dot(th, sh), -1f, 1f));
                }
                Leg(lul, lll, lft, out float dlh, out float dlk); Leg(rul, rll, rft, out float drh, out float drk);
                if (mirror) { f.lHip = drh; f.lKnee = drk; f.rHip = dlh; f.rKnee = dlk; } else { f.lHip = dlh; f.lKnee = dlk; f.rHip = drh; f.rKnee = drk; }
                f.legs = true;
            }

            // Bow: the chest leaning forward over the hips.
            Vector3 spine = (head != null ? head.position : chest.position + up * 0.3f) - hips.position;
            f.waist = Mathf.Atan2(Vector3.Dot(spine, hf), Vector3.Dot(spine, up));
            // Head turn and nod against the torso.
            if (head != null)
            {
                Vector3 hfw = Vector3.ProjectOnPlane(head.forward, up);
                f.neckYaw = hfw.sqrMagnitude > 1e-4f ? -Vector3.SignedAngle(sf, hfw, up) * Mathf.Deg2Rad : 0f;
                f.neckPitch = 0f;
            }

            // Turning: the hips' heading against the spot's front, unwrapped so full spins keep counting.
            float hd = -Vector3.SignedAngle(Vector3.ProjectOnPlane(refT.forward, up), hf, up) * Mathf.Deg2Rad;
            if (first) { lastHeading = hd; unwrapped = hd; slowHeading = hd; }
            float dh = Mathf.DeltaAngle(lastHeading * Mathf.Rad2Deg, hd * Mathf.Rad2Deg) * Mathf.Deg2Rad;
            unwrapped += dh; lastHeading = hd;
            slowHeading = Mathf.Lerp(slowHeading, unwrapped, 1f - Mathf.Exp(-dt / 1.2f));
            f.heading = unwrapped;
            f.twist = Mathf.Clamp(unwrapped - slowHeading, -0.8f, 0.8f);

            // Shape of the move.
            float hipY = hips.position.y;
            if (float.IsNaN(standHipY) || hipY > standHipY) standHipY = hipY; else standHipY = Mathf.Lerp(standHipY, hipY, 1f - Mathf.Exp(-dt / 8f));
            f.bob = Mathf.Max(0f, standHipY - hipY);
            float headY = head != null ? head.position.y : hipY + 0.6f;
            float top = Mathf.Max(lh.position.y, rh.position.y);
            f.up01 = Mathf.Clamp01(Mathf.InverseLerp(hipY, headY + 0.25f, top));
            float Out(Transform h) => Vector3.ProjectOnPlane(h.position - chest.position, up).magnitude;
            f.reach01 = Mathf.Clamp01(Mathf.InverseLerp(0.2f, armLen + 0.1f, Mathf.Max(Out(lh), Out(rh))));
            float apart = (lh.position - rh.position).magnitude;
            f.together01 = Mathf.Clamp01(Mathf.InverseLerp(0.45f, 0.12f, apart));
            f.wide01 = Mathf.Clamp01(Mathf.InverseLerp(0.5f, 2f * armLen, Mathf.Abs(Vector3.Dot(lh.position - rh.position, sr))));
            Vector3 off = refT.InverseTransformPoint(hips.position);
            f.side = mirror ? off.x : -off.x;           // the dancer's right is the facing robot's left
            f.forward = mirror ? off.z : -off.z;

            if (!first && dt > 0f && lPrev.HasValue && rPrev.HasValue)
            {
                float v = ((lh.position - lPrev.Value).magnitude + (rh.position - rPrev.Value).magnitude) * 0.5f / dt;
                energy = Mathf.Lerp(energy, Mathf.Min(v, 6f), 1f - Mathf.Exp(-dt / 0.25f));
            }
            lPrev = lh.position; rPrev = rh.position;
            f.energy = energy;
            if (mirror) { f.heading = -f.heading; f.twist = -f.twist; f.neckYaw = -f.neckYaw; }
            first = false;
            Now = f; Valid = true;
            return true;
        }
    }
}
