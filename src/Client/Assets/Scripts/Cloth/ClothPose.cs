using Unity.Collections;
using Unity.Mathematics;

namespace Mmorpg.Client.Cloth
{
    // The memoryless pose shared by all levels of detail and by the Blender reviews.
    // Guide the cloth first, then resolve contacts from each chain's root to its hem.
    // Keep this in sync with cloth_core.py and the kinematic fixtures.
    public static class ClothPose
    {
        // The samples of a bone: its end, its middle, half way to the left and right neighbour at its
        // end, and the middle of the cloth between it and each neighbour's bone beside it.
        public const int Samples = 6;
        public const int EndSample = 0;
        public const int MiddleSample = 1;
        public const int LeftSample = 2;
        public const int RightSample = 3;
        public const int LeftMiddleSample = 4;
        public const int RightMiddleSample = 5;

        // A bone swings by at most this many degrees; a sample it does not take out of a collider by
        // then, it does not try to, and a swing toward that is taken less and less from this many
        // degrees before.
        public const float MaxSwingDegrees = 165f;
        public const float SwingFadeDegrees = 30f;

        // The swing toward where a sample leaves a collider advances this many times, each time by
        // the sample's depth over this many times the farthest the sample moves per radian, which
        // never passes where it first leaves even where the collider is wider one way than another.
        public const int AdvanceSteps = 8;
        public const float AdvanceSafety = 1.5f;

        // Outward projection beyond profile slack for one unit of pressure.
        // ContactShare rounds the transition to full support around that pressure.
        public const float FollowReach = 0.3f;

        // The rig's heel threshold controls the ramp from bind to full leverage.
        public const float HeelLiftDot = 0.8f;

        // The gap a cloak's cloth keeps from the cloth of a robe's skirt under it, in meters.
        public const float LayerGap = 0.01f;

        // An arm moves a sample of a cloak out by at most about this far, in meters, as far as it
        // comes into it at first and less and less beyond; farther, the arm comes through the edge
        // rather than throw the chain.
        public const float ArmPush = 0.08f;

        // A sample leaves a collider at its full angle when the swing moves it this straight out of
        // the collider where it leaves, as a cosine, and at none when the swing moves it along it:
        // between, the angle is taken in part, so it changes smoothly where the swing stops helping.
        public const float ExitAlong = 0.3f;

        // The cloth starts to give way when a collider comes this close to a sample, in meters, and
        // lies on it once the collider is as far into it: between, it keeps a little more clearance,
        // so its motion starts and ends without a jolt.
        public const float ContactBand = 0.02f;

        // A bone this close to the way its chain faces has no plane to swing in.
        private const float SwingSideMinimum = 1e-4f;

        private const float NoDepth = -1e30f;

        // The way a chain faces: from the hips at its angle, or from the capsule its kind's frame is,
        // such as the head's for a hood.
        public static float3 Outward(in ClothChainData chain, in ClothLegs legs, NativeArray<ClothCapsule> capsules, int capsuleStart,
            int frameCapsule)
        {
            math.sincos(math.radians(chain.Angle), out var sin, out var cos);
            if (frameCapsule >= 0)
            {
                var frame = capsules[capsuleStart + frameCapsule];
                return frame.Front * cos + frame.Side * sin;
            }

            return legs.Valid ? legs.Forward * cos + legs.Right * sin : float3.zero;
        }

        // When both thighs rise together, the waist needs a continuous panel over the
        // lap. A single high knee in a stride must still leave the other side free.
        public static float LapWeight(in ClothLegs legs)
        {
            if (!legs.Valid)
            {
                return 0f;
            }

            var down = math.cross(legs.Right, legs.Forward);
            var left = ClothMath.Rotate(legs.ThighL, down);
            var right = ClothMath.Rotate(legs.ThighR, down);
            var raised = 1f - math.max(math.dot(down, left), math.dot(down, right));
            var forward = math.min(math.dot(legs.Forward, left), math.dot(legs.Forward, right));
            return math.smoothstep(0.18f, 0.55f, raised) * math.smoothstep(0.1f, 0.5f, forward);
        }

        private static void DrapeLap(in ClothChainData chain, in ClothLegs legs, NativeArray<ClothBone> bones,
            NativeArray<float3> directions, float weight)
        {
            math.sincos(math.radians(chain.Angle), out var sin, out var cos);
            var down = math.cross(legs.Right, legs.Forward);
            var side = math.clamp(sin * 1.5f, -1f, 1f);
            var left = ClothMath.Rotate(legs.ThighL, down);
            var right = ClothMath.Rotate(legs.ThighR, down);
            var thigh = math.lerp(left, right, 0.5f + 0.5f * side);
            var covered = math.saturate(0.72f + cos);
            var across = thigh - down * (0.38f * math.saturate(0.35f + cos)) + legs.Right * (0.32f * sin);
            var upper = math.lerp(down, across, covered);
            var outward = side * math.dot(thigh, legs.Right);
            var seam = math.saturate(1f - 2f * math.abs(cos));
            var lift = seam * math.smoothstep(0.2f, 0.65f, outward);
            // Keep the side seam close at the hip unless the thigh opens out.
            var gather = 0.42f * sin * seam * (1f - math.smoothstep(0f, 0.3f, outward));
            var lower = down - legs.Forward * (0.08f * math.max(0f, cos)) + legs.Right * (0.06f * sin);
            for (var index = 0; index < chain.BoneCount; index++)
            {
                var bone = chain.BoneStart + index;
                // The outside thigh needs room next to the waistband in a sideways fall.
                var way = bones[bone].Beside == ClothLegPart.Thigh ? upper : lower;
                if (index == 0)
                {
                    var front = math.max(0f, cos);
                    way += legs.Forward * (0.32f * front) - down * (0.95f * lift + 0.46f * front);
                    way -= legs.Right * gather;
                }
                else
                {
                    way += legs.Right * (gather / 3f);
                }
                directions[bone] = ClothMath.Normalized(math.lerp(directions[bone], ClothMath.Normalized(way), weight));
            }
        }

        // Project the moving legs onto each strip's hanging plane. A foot beyond the hem loses
        // leverage, as does a foot across the back. Spread the clearance over the whole drop,
        // keeping a soft shoulder and letting the hem fall back toward the hanging direction.
        private static void DrapeBack(in ClothChainData chain, in ClothLegs legs, NativeArray<ClothCapsule> capsules,
            int capsuleStart, int capsuleCount, NativeArray<float3> hanging, NativeArray<float3> directions, float motion,
            float kick, float layer)
        {
            var root = hanging[chain.ParticleStart];
            var drop = hanging[chain.ParticleStart + chain.BoneCount] - root;
            var length = math.max(1e-5f, math.length(drop));
            var down = drop / length;
            var back = ClothMath.Normalized(down * math.dot(down, legs.Forward) - legs.Forward);
            var skirt = chain.Kind == ClothKind.Skirt;
            var slope = 0f;
            for (var index = 0; index < capsuleCount; index++)
            {
                var capsule = capsules[capsuleStart + index];
                if (capsule.Role != ClothRoles.Leg)
                {
                    continue;
                }

                slope = math.max(slope, LegSlope(capsule.A - root, capsule.Widest, length, down, back, legs.Right, skirt));
                slope = math.max(slope, LegSlope(capsule.B - root, capsule.Widest, length, down, back, legs.Right, skirt));
            }

            // The skirt retains an arc as a high heel passes the other leg. Combining
            // the two slopes in quadrature avoids a snap at the change of support.
            if (skirt)
            {
                slope = math.sqrt(slope * slope + kick * kick);
            }

            var bend = skirt
                ? math.min(1.22f, 1.15f * math.atan(slope)) * math.smoothstep(0f, math.max(1e-5f, 2f * chain.Slack), slope)
                : math.atan(math.max(0f, slope + layer / length - chain.Slack)) * 1.45f;
            bend *= motion;
            // A prone character's back supports the shoulders, but the hem drops
            // towards the legs. A skirt underneath leaves less room for the drop.
            var dropAngle = skirt ? 0f : math.smoothstep(0.88f, 0.995f, -legs.Forward.y) * (layer > 0f ? 0.24f : 0.32f);
            if (skirt)
            {
                // Leave room across the boot, even when the hips roll away from it.
                var spread = math.sin(math.radians(chain.Angle)) * 0.45f;
                back = ClothMath.Normalized(back + legs.Right * spread);
            }

            for (var index = 0; index < chain.BoneCount; index++)
            {
                var particle = chain.ParticleStart + index;
                var rest = ClothMath.Normalized(hanging[particle + 1] - hanging[particle]);
                var t = (index + 0.5f) / chain.BoneCount;
                var arc = skirt ? 0.62f + 3.2f * t * (1f - t) - 0.58f * t : 8f * t * t * (1f - t);
                math.sincos(bend * arc - dropAngle * math.smoothstep(0.25f, 0.8f, t), out var sin, out var cos);
                directions[chain.BoneStart + index] = ClothMath.Normalized(rest * cos + back * sin);
            }
        }

        private static float LegSlope(float3 offset, float radius, float length, float3 down, float3 back, float3 right, bool skirt)
        {
            var along = math.dot(offset, down);
            var depth = along / length;
            var reach = 1f - math.smoothstep(skirt ? 1f : 0.9f, 1.3f, depth);
            var side = math.dot(offset, right) / length;
            var local = 1f - math.saturate((skirt ? 4f : 6f) * side * side);
            if (skirt)
            {
                reach *= math.smoothstep(0.1f, 0.35f, depth);
            }

            return reach * local * (math.dot(offset, back) + radius) / math.max(along, (skirt ? 0.28f : 0.45f) * length);
        }

        // Keep the side seam and rear corner outside a wide stance as the hips roll.
        private static void Widen(in ClothChainData chain, in ClothLegs legs, float2 span, float motion,
            NativeArray<float3> hanging, NativeArray<float3> directions)
        {
            var root = chain.ParticleStart;
            var length = math.max(1e-5f, math.distance(hanging[root + chain.BoneCount], hanging[root]));
            var width = (chain.Angle < 0f ? span.x : span.y) / length;
            var side = math.abs(chain.Angle) == 90f;
            var spread = math.max(0f, width - (side ? 0.32f : 0.22f)) * (side ? 0.9f : 1.5f) * motion;
            if (spread > 0f)
            {
                var outwards = legs.Right * (math.sign(chain.Angle) * spread);
                for (var index = 0; index < chain.BoneCount; index++)
                {
                    var bone = chain.BoneStart + index;
                    directions[bone] = ClothMath.Normalized(directions[bone] + outwards);
                }
            }
        }

        // Meet full contact with zero slope so a passing knee does not snap into place.
        private static float ContactShare(float pressure)
        {
            var tail = math.saturate(1.5f - pressure);
            return math.min(pressure, 1f - 0.5f * tail * tail);
        }

        // The front three strips have two bones above the knee and two below it.
        internal static bool OverKnee(in ClothChainData chain) =>
            chain.Kind == ClothKind.Skirt && chain.BoneCount == 4 && math.abs(chain.Angle) < 90f;

        // Ease the front over a raised knee. The outer segments compensate for
        // the rounded turn so the waist lifts first and the hem can fall back.
        private static void RoundKnee(in ClothChainData chain, in ClothLegs legs, NativeArray<float3> directions)
        {
            var first = chain.BoneStart;
            var turn = directions[first + 1] - directions[first + 2];
            turn -= legs.Right * math.dot(turn, legs.Right);
            var weight = math.smoothstep(0f, 0.4f, math.dot(turn, legs.Forward));
            if (weight <= 0f)
            {
                return;
            }

            turn *= weight;
            directions[first] = ClothMath.Normalized(directions[first] + 0.20f * turn);
            directions[first + 1] = ClothMath.Normalized(directions[first + 1] - 0.30f * turn);
            directions[first + 2] = ClothMath.Normalized(directions[first + 2] + 0.30f * turn);
            directions[first + 3] = ClothMath.Normalized(directions[first + 3] - 0.20f * turn);
        }

        private static void FollowLegs(in ClothChainData chain, in ClothLegs legs, NativeArray<ClothBone> bones,
            NativeArray<float3> hanging, NativeArray<float3> directions)
        {
            math.sincos(math.radians(chain.Angle), out var sin, out var cos);
            var outward = legs.Forward * cos + legs.Right * sin;
            var leftSide = math.min(1f, 1f - sin);
            var rightSide = math.min(1f, 1f + sin);
            for (var index = 0; index < chain.BoneCount; index++)
            {
                var particle = chain.ParticleStart + index;
                var hangingDirection = ClothMath.Normalized(hanging[particle + 1] - hanging[particle]);
                var direction = hangingDirection;
                var part = bones[chain.BoneStart + index].Beside;
                if (legs.Valid && part != ClothLegPart.None)
                {
                    var left = ClothMath.Rotate(part == ClothLegPart.Thigh ? legs.ThighL : legs.ShinL, hangingDirection);
                    var right = ClothMath.Rotate(part == ClothLegPart.Thigh ? legs.ThighR : legs.ShinR, hangingDirection);
                    // Keep the relative pressure of both legs when they exceed full reach together.
                    var leftReach = math.max(0f, (math.dot(left - hangingDirection, outward) - chain.Slack) / FollowReach);
                    var rightReach = math.max(0f, (math.dot(right - hangingDirection, outward) - chain.Slack) / FollowReach);
                    var reach = math.max(leftSide * ContactShare(leftReach), rightSide * ContactShare(rightReach));
                    leftReach *= leftSide;
                    rightReach *= rightSide;
                    if (reach > 0f)
                    {
                        var share = rightReach * rightReach / (leftReach * leftReach + rightReach * rightReach);
                        direction = ClothMath.SlerpDirections(hangingDirection, ClothMath.SlerpDirections(left, right, share), reach);
                    }

                    if (part == ClothLegPart.Shin && cos > 0.5f)
                    {
                        // Let the front return under a lifted knee as both shins recede.
                        var trailing = math.min(math.dot(hangingDirection - left, legs.Forward),
                            math.dot(hangingDirection - right, legs.Forward));
                        direction = ClothMath.Normalized(math.lerp(hangingDirection, direction, 0.6f)
                            - legs.Forward * (0.7f * math.max(0f, trailing)));
                    }
                }

                directions[chain.BoneStart + index] = ClothMath.Normalized(direction);
            }
        }

        // How far a point lies within a capsule and a margin: positive inside.
        public static float Depth(in ClothCapsule capsule, NativeArray<float> radii, float3 point, float margin)
        {
            var away = point - ClothMath.Closest(point, capsule.A, capsule.B);
            return RadiusToward(capsule, radii, away) + margin - math.length(away);
        }

        // The radius toward a direction from a capsule's axis, blended between the two directions
        // around it that were measured.
        public static float RadiusToward(in ClothCapsule capsule, NativeArray<float> radii, float3 away)
        {
            var count = capsule.RadiiCount;
            if (count == 1)
            {
                return radii[capsule.RadiiStart] * capsule.Scale;
            }

            var angle = math.atan2(math.dot(away, capsule.Side), math.dot(away, capsule.Front));
            var position = (angle + math.PI) / (2f * math.PI) * count - 0.5f;
            var lower = (int)math.floor(position);
            var share = position - lower;
            var below = ((lower % count) + count) % count;
            var above = (((lower + 1) % count) + count) % count;
            return (radii[capsule.RadiiStart + below] * (1f - share) + radii[capsule.RadiiStart + above] * share) * capsule.Scale;
        }

        // How far a chain's garment's cloth lies within a particle, scaled with the body.
        public static float Within(NativeArray<ClothParticle> particles, int particle, float scale)
        {
            var found = particles[particle];
            return found.HasCloth ? found.Within * scale : 0f;
        }

        // The margin every sample of every bone of a body keeps from every capsule, laid in the body's
        // bind pose: the one its cloth keeps, the profile's and how far the cloth lies within it, but
        // no more than it has there less the contact band, so nothing gives way in the bind pose. By
        // bone of the body, sample, then capsule.
        public static void Margins(int chainStart, int chainCount, int boneStart, int capsuleStart, int capsuleCount, float scale,
            NativeArray<ClothChainData> chains, NativeArray<ClothParticle> particles, NativeArray<ClothCapsule> bindCapsules,
            NativeArray<float> radii, NativeArray<float3> bindHanging, NativeArray<float> margins, int marginStart)
        {
            for (var chainIndex = 0; chainIndex < chainCount; chainIndex++)
            {
                var chain = chains[chainStart + chainIndex];
                for (var index = 0; index < chain.BoneCount; index++)
                {
                    var particle = chain.ParticleStart + index;
                    var end = bindHanging[particle + 1];
                    var row = marginStart + ((chain.BoneStart - boneStart + index) * Samples) * capsuleCount;
                    for (var sample = 0; sample < Samples; sample++)
                    {
                        var exists = SampleAt(chainStart, chain, index, sample, bindHanging[particle], end, chains, bindHanging, 0, particles,
                            scale, out var point, out var within);
                        var own = chain.Margin + within;
                        for (var capsule = 0; capsule < capsuleCount; capsule++)
                        {
                            var depth = exists ? Depth(bindCapsules[capsuleStart + capsule], radii, point, 0f) : NoDepth;
                            margins[row + sample * capsuleCount + capsule] = math.min(own, -depth - ContactBand);
                        }
                    }
                }
            }
        }

        // The neighbour a sample of a bone lies toward, and -1 for the edge of an open strip of
        // chains, where it lies as far beyond the bone as the cloth toward the neighbour on the
        // other side; false for a bone with no neighbour beside it.
        private static bool Toward(int chainStart, in ClothChainData chain, int index, int sample, NativeArray<ClothChainData> chains,
            out int neighbour, out float side)
        {
            var left = sample == LeftSample || sample == LeftMiddleSample;
            neighbour = left ? chain.Left : chain.Right;
            side = 1f;
            if (neighbour >= 0 && index + 1 <= chains[chainStart + neighbour].BoneCount)
            {
                return true;
            }

            neighbour = left ? chain.Right : chain.Left;
            side = -1f;
            return neighbour >= 0 && index + 1 <= chains[chainStart + neighbour].BoneCount;
        }

        // Where a sample of a bone lies when the bone ends at a point, and how far its cloth lies
        // within it; false for a bone with no neighbour beside it. The cloth toward a neighbour lies
        // half way to it as the chains follow the legs, in followed from the particle at its offset
        // on, and moves with the bone.
        private static bool SampleAt(int chainStart, in ClothChainData chain, int index, int sample, float3 start, float3 end,
            NativeArray<ClothChainData> chains, NativeArray<float3> followed, int followedOffset, NativeArray<ClothParticle> particles,
            float scale, out float3 point, out float within)
        {
            var particle = chain.ParticleStart + index;
            switch (sample)
            {
                case EndSample:
                    point = end;
                    within = Within(particles, particle + 1, scale);
                    return true;
                case MiddleSample:
                    point = math.lerp(start, end, 0.5f);
                    within = 0.5f * (Within(particles, particle, scale) + Within(particles, particle + 1, scale));
                    return true;
                default:
                    if (!Toward(chainStart, chain, index, sample, chains, out var neighbour, out var side))
                    {
                        point = float3.zero;
                        within = 0f;
                        return false;
                    }

                    // Beyond the edge the cloth is the bone's own.
                    var other = chains[chainStart + neighbour].ParticleStart + index + 1;
                    var otherWithin = side > 0f ? Within(particles, other, scale) : Within(particles, particle + 1, scale);
                    var otherStartWithin = side > 0f ? Within(particles, other - 1, scale) : Within(particles, particle, scale);
                    var toEnd = side * (followed[other - followedOffset] - followed[particle + 1 - followedOffset]);
                    if (sample == LeftSample || sample == RightSample)
                    {
                        point = end + 0.5f * toEnd;
                        within = 0.5f * (Within(particles, particle + 1, scale) + otherWithin);
                        return true;
                    }

                    var toStart = side * (followed[other - 1 - followedOffset] - followed[particle - followedOffset]);
                    point = math.lerp(start, end, 0.5f) + 0.25f * (toStart + toEnd);
                    within = 0.25f * (Within(particles, particle, scale) + Within(particles, particle + 1, scale) + otherStartWithin
                        + otherWithin);
                    return true;
            }
        }

        // Lays every chain of a body in a pose: the kinds in the order their cloth lies on the body,
        // and the outer side of a robe's skirt before a cloak over it.
        // The body's chains are in that order, its capsules posed, and hanging holds where every
        // particle hangs from its posed parent; positions takes where they are laid, and directions,
        // by bone, the way each bone follows the legs.
        public static void Lay(int chainStart, int chainCount, int boneStart, int capsuleStart, int capsuleCount, int marginStart,
            float scale, in ClothLegs legs, NativeArray<int> frameCapsules, NativeArray<ClothChainData> chains,
            NativeArray<ClothBone> bones, NativeArray<ClothParticle> particles, NativeArray<ClothCapsule> capsules,
            NativeArray<float> radii, NativeArray<float> margins, NativeArray<float3> hanging, NativeArray<float3> positions,
            NativeArray<float3> directions)
        {
            // Every chain as it follows the legs, before it swings: what the cloth toward a neighbour
            // is sampled toward.
            var first = chainCount > 0 ? chains[chainStart].ParticleStart : 0;
            var followed = new NativeArray<float3>(math.max(ParticleCount(chainStart, chainCount, chains), 1), Allocator.Temp);
            var lap = LapWeight(legs);
            var down = math.cross(legs.Right, legs.Forward);
            var shin = math.min(math.dot(down, ClothMath.Rotate(legs.ShinL, down)), math.dot(down, ClothMath.Rotate(legs.ShinR, down)));
            var motion = math.smoothstep(0f, 1f - HeelLiftDot, math.sqrt(math.max(0f, 1f - shin)));
            var kick = 0.25f * math.saturate(HeelLiftDot - shin);
            var span = float2.zero;
            for (var index = 0; index < capsuleCount; index++)
            {
                var capsule = capsules[capsuleStart + index];
                if (capsule.Role == ClothRoles.Leg)
                {
                    var side = math.dot(capsule.B - legs.Hips, legs.Right);
                    span = math.max(span, new float2(-side, side));
                }
            }

            var layer = 0f;
            for (var chainIndex = 0; chainIndex < chainCount; chainIndex++)
            {
                var chain = chains[chainStart + chainIndex];
                if (chain.Kind == ClothKind.Skirt && chain.ReachKnown && math.abs(chain.Angle) > 90f)
                {
                    var hem = particles[chain.ParticleStart + chain.BoneCount];
                    layer = math.max(layer, hem.Beyond * scale * 0.5f);
                }
            }

            for (var chainIndex = 0; chainIndex < chainCount; chainIndex++)
            {
                var chain = chains[chainStart + chainIndex];
                if (legs.Valid && (chain.Kind == ClothKind.Cloak || (chain.Kind == ClothKind.Skirt && math.abs(chain.Angle) > 90f)))
                {
                    DrapeBack(chain, legs, capsules, capsuleStart, capsuleCount, hanging, directions, motion, kick, layer);
                }
                else
                {
                    FollowLegs(chain, legs, bones, hanging, directions);
                }

                var angle = math.abs(chain.Angle);
                if (legs.Valid && OverKnee(chain))
                {
                    RoundKnee(chain, legs, directions);
                }

                if (legs.Valid && chain.Kind == ClothKind.Skirt && angle >= 90f && angle < 180f)
                {
                    Widen(chain, legs, span, motion, hanging, directions);
                }

                if (lap > 0f && chain.Kind == ClothKind.Skirt)
                {
                    DrapeLap(chain, legs, bones, directions, lap);
                }

                var point = hanging[chain.ParticleStart];
                followed[chain.ParticleStart - first] = point;
                for (var index = 0; index < chain.BoneCount; index++)
                {
                    var length = math.length(hanging[chain.ParticleStart + index + 1] - hanging[chain.ParticleStart + index]);
                    point += directions[chain.BoneStart + index] * length;
                    followed[chain.ParticleStart + index + 1 - first] = point;
                }
            }

            Collide(chainStart, chainCount, boneStart, capsuleStart, capsuleCount, marginStart, scale, legs, frameCapsules, chains,
                particles, capsules, radii, margins, hanging, followed, first, positions, directions, ClothRoles.None, true, default);
            followed.Dispose();
        }

        // How many particles a body's chains have.
        public static int ParticleCount(int chainStart, int chainCount, NativeArray<ClothChainData> chains)
        {
            var count = 0;
            for (var chainIndex = 0; chainIndex < chainCount; chainIndex++)
            {
                count += chains[chainStart + chainIndex].BoneCount + 1;
            }

            return count;
        }

        // Lays every chain of a body from its root along the directions its bones were given, each
        // bone swung out of what its kind collides with, but for the roles skipped: the last pass of
        // the target pose, and of the springs on top of it. Followed holds where every chain lies
        // before it swings, from its first particle at the offset on, which the cloth toward a
        // neighbour is sampled toward. With the contact band the cloth gives way before a collider
        // reaches it, as the target pose lays it; without, it is only taken out of the colliders,
        // so laying cloth again that lies outside them leaves it where it is. The springs lay their
        // cloth without the band and the arms, which lift a cloak by a share of how far they come
        // into it rather than out of it; and they let every sample lie as deep in a collider as it
        // lies where the target pose lays the chains, at the targets given, so the target pose stays
        // where it is. Without targets, not created, no sample lies deeper than its margin allows.
        public static void Collide(int chainStart, int chainCount, int boneStart, int capsuleStart, int capsuleCount, int marginStart,
            float scale, in ClothLegs legs, NativeArray<int> frameCapsules, NativeArray<ClothChainData> chains,
            NativeArray<ClothParticle> particles, NativeArray<ClothCapsule> capsules, NativeArray<float> radii, NativeArray<float> margins,
            NativeArray<float3> hanging, NativeArray<float3> followed, int first, NativeArray<float3> positions, NativeArray<float3> directions,
            ClothRoles skip, bool banded, NativeArray<float3> targets)
        {
            for (var chainIndex = 0; chainIndex < chainCount; chainIndex++)
            {
                var chain = chains[chainStart + chainIndex];
                for (var index = 0; index <= chain.BoneCount; index++)
                {
                    positions[chain.ParticleStart + index] = hanging[chain.ParticleStart + index];
                }
            }

            // The hips' upright axis, which a skirt hangs around however the body lies.
            var up = legs.Valid ? ClothMath.Normalized(math.cross(legs.Forward, legs.Right)) : new float3(0f, 1f, 0f);
            var lap = LapWeight(legs);
            var surface = new NativeList<Panel>(Allocator.Temp);
            var targetSurface = new NativeList<Panel>(Allocator.Temp);
            var surfaceBuilt = false;
            for (var kind = ClothKind.Skirt; kind <= ClothKind.Hood; kind++)
            {
                for (var chainIndex = 0; chainIndex < chainCount; chainIndex++)
                {
                    var chain = chains[chainStart + chainIndex];
                    if (chain.Kind != kind)
                    {
                        continue;
                    }

                    var outward = Outward(chain, legs, capsules, capsuleStart, frameCapsules[chainStart + chainIndex]);
                    var under = kind == ClothKind.Cloak && surfaceBuilt;
                    // In a deep fold the way out above the knees is up, even as the thigh
                    // passes horizontal and forward would push a panel down through it.
                    var overKnee = lap > 0f && kind == ClothKind.Skirt && math.abs(chain.Angle) < 90f
                        ? math.lerp(outward, up, 0.72f * lap)
                        : outward;
                    for (var index = 0; index < chain.BoneCount; index++)
                    {
                        var away = 2 * index < chain.BoneCount ? overKnee : outward;
                        LayBone(chainStart, chain, index, away, boneStart, capsuleStart, capsuleCount, marginStart, scale, up, legs,
                            under, surface, targetSurface, chains, particles, capsules, radii, margins, hanging, followed, first, positions,
                            directions, chain.Collides & ~skip, banded, targets);
                    }
                }

                if (kind == ClothKind.Skirt && legs.Valid && Covers(chainStart, chainCount, chains, ClothKind.Skirt)
                    && Covers(chainStart, chainCount, chains, ClothKind.Cloak))
                {
                    BuildSurface(chainStart, chainCount, scale, legs, up, capsules, capsuleStart, frameCapsules, chains, particles, positions, surface);
                    surfaceBuilt = surface.Length > 0;
                    if (targets.IsCreated)
                    {
                        BuildSurface(chainStart, chainCount, scale, legs, up, capsules, capsuleStart, frameCapsules, chains, particles, targets,
                            targetSurface);
                    }
                }
            }

            surface.Dispose();
            targetSurface.Dispose();
        }

        private static bool Covers(int chainStart, int chainCount, NativeArray<ClothChainData> chains, ClothKind kind)
        {
            for (var chainIndex = 0; chainIndex < chainCount; chainIndex++)
            {
                var chain = chains[chainStart + chainIndex];
                if (chain.Kind == kind && chain.ReachKnown)
                {
                    return true;
                }
            }

            return false;
        }

        // Swings one bone outward from where its chain's particle before it lies, by the smallest
        // angle that clears its samples, and lays its end there.
        private static void LayBone(int chainStart, in ClothChainData chain, int index, float3 outward, int boneStart, int capsuleStart,
            int capsuleCount, int marginStart, float scale, float3 up, in ClothLegs legs, bool under, NativeList<Panel> surface,
            NativeList<Panel> targetSurface, NativeArray<ClothChainData> chains, NativeArray<ClothParticle> particles,
            NativeArray<ClothCapsule> capsules,
            NativeArray<float> radii, NativeArray<float> margins, NativeArray<float3> hanging, NativeArray<float3> followed,
            int followedOffset, NativeArray<float3> positions, NativeArray<float3> directions, ClothRoles collides, bool banded,
            NativeArray<float3> targets)
        {
            var particle = chain.ParticleStart + index;
            var start = positions[particle];
            var direction = directions[chain.BoneStart + index];
            var length = math.length(hanging[particle + 1] - hanging[particle]);
            var side = outward - direction * math.dot(outward, direction);
            var sideLength = math.length(side);
            if (length < 1e-6f)
            {
                return;
            }

            if (sideLength < SwingSideMinimum)
            {
                positions[particle + 1] = start + direction * length;
                return;
            }

            side /= sideLength;
            var row = marginStart + ((chain.BoneStart - boneStart + index) * Samples) * capsuleCount;
            var swing = new Swing
            {
                ChainStart = chainStart,
                Chain = chain,
                Index = index,
                Start = start,
                Direction = direction,
                Side = side,
                Length = length,
                Row = row,
                CapsuleStart = capsuleStart,
                CapsuleCount = capsuleCount,
                Scale = scale,
                Band = banded ? ContactBand * scale : 0f,
                Up = up,
                Hips = legs.Hips,
                FollowedOffset = followedOffset,
                Targets = targets,
                TargetSurface = targetSurface,
            };

            // A capsule farther from the bone's start than the farthest its samples lie from there in
            // any swing, its widest radius, the largest margin a sample keeps from it, and the contact
            // band never reaches a sample.
            var reach = swing.SampleReach(chains, followed) + swing.Band;
            var candidates = new FixedList64Bytes<byte>();
            for (var capsule = 0; capsule < capsuleCount && candidates.Length < candidates.Capacity; capsule++)
            {
                var found = capsules[capsuleStart + capsule];
                if ((found.Role & collides) != 0
                    && math.distance(start, ClothMath.Closest(start, found.A, found.B)) - found.Widest
                    <= reach + swing.LargestMargin(capsule, margins))
                {
                    candidates.Add((byte)capsule);
                }
            }

            // Each sample leaves each collider at its own angle, which changes smoothly with the pose;
            // the bone swings to the largest of them.
            var angle = 0f;
            var hangingEnd = swing.End(0f);
            for (var sample = 0; sample < Samples; sample++)
            {
                if (!SampleAt(chainStart, chain, index, sample, start, hangingEnd, chains, followed, followedOffset, particles, scale,
                    out var hangingPoint, out var hangingWithin))
                {
                    continue;
                }

                for (var candidate = 0; candidate < candidates.Length; candidate++)
                {
                    var capsule = candidates[candidate];
                    var exit = (capsules[capsuleStart + capsule].Role & ClothRoles.Arm) != 0
                        ? swing.ArmAngle(sample, capsule, hangingPoint, capsules, radii, margins)
                        : swing.ExitAngle(sample, capsule, hangingPoint, hangingWithin, chains, particles, capsules, radii, margins, followed,
                            surface);
                    angle = math.max(angle, exit);
                }

                if (under && sample <= MiddleSample)
                {
                    angle = math.max(angle, swing.ExitAngle(sample, SurfaceCollider, hangingPoint, hangingWithin, chains, particles, capsules,
                        radii, margins, followed, surface));
                }
            }

            positions[particle + 1] = swing.End(angle);
        }

        // The collider of a sample that is the outer side of a skirt rather than a capsule.
        private const int SurfaceCollider = -1;

        // One bone's swing: where its end lies at an angle, and the angle at which a sample leaves a
        // collider.
        private struct Swing
        {
            public int ChainStart;
            public ClothChainData Chain;
            public int Index;
            public float3 Start;
            public float3 Direction;
            public float3 Side;
            public float Length;
            public int Row;
            public int CapsuleStart;
            public int CapsuleCount;
            public float Scale;
            public float Band;
            public NativeArray<float3> Targets;
            public NativeList<Panel> TargetSurface;
            public float3 Up;
            public float3 Hips;
            public int FollowedOffset;

            public float3 End(float angle)
            {
                math.sincos(angle, out var sin, out var cos);
                return Start + (Direction * cos + Side * sin) * Length;
            }

            // The farthest any sample of the bone lies from its start in any swing: the end at the
            // bone's length, the middle at half of it, and the cloth toward a neighbour as far again
            // as its share of the way to the neighbour.
            public float SampleReach(NativeArray<ClothChainData> chains, NativeArray<float3> followed)
            {
                var reach = Length;
                var particle = Chain.ParticleStart + Index;
                for (var sample = LeftSample; sample < Samples; sample++)
                {
                    if (!Toward(ChainStart, Chain, Index, sample, chains, out var neighbour, out _))
                    {
                        continue;
                    }

                    var other = chains[ChainStart + neighbour].ParticleStart + Index + 1;
                    var toEnd = math.length(followed[other - FollowedOffset] - followed[particle + 1 - FollowedOffset]);
                    var toStart = math.length(followed[other - 1 - FollowedOffset] - followed[particle - FollowedOffset]);
                    reach = math.max(reach, sample == LeftSample || sample == RightSample
                        ? Length + 0.5f * toEnd
                        : 0.5f * Length + 0.25f * (toStart + toEnd));
                }

                return reach;
            }

            // The largest margin a sample of the bone keeps from a capsule.
            public float LargestMargin(int capsule, NativeArray<float> margins)
            {
                var largest = margins[Row + capsule];
                for (var sample = 1; sample < Samples; sample++)
                {
                    largest = math.max(largest, margins[Row + sample * CapsuleCount + capsule]);
                }

                return largest * Scale;
            }

            // How far a sample moves per radian of the swing: as the end, or the middle of the bone.
            public float Moves(int sample)
            {
                return (sample == MiddleSample || sample == LeftMiddleSample || sample == RightMiddleSample ? 0.5f : 1f) * Length;
            }

            // How deep a sample lies in a collider as the bone hangs, with the clearance the contact
            // band keeps: none outside the band, its depth once the collider is the band deep into it,
            // and between, a little more.
            public float BandDepth(float depth)
            {
                var band = Band;
                return depth <= -band ? 0f : depth >= band ? depth : (depth + band) * (depth + band) / (4f * band);
            }

            // The angle an arm swings a bone by: its sample moved out as far as the arm comes into it,
            // saturated at the arm's push.
            public float ArmAngle(int sample, int collider, float3 hangingPoint, NativeArray<ClothCapsule> capsules, NativeArray<float> radii,
                NativeArray<float> margins)
            {
                var depth = BandDepth(HangingDepth(sample, collider, hangingPoint, 0f, capsules, radii, margins, default));
                var push = ArmPush * Scale;
                return push * math.tanh(depth / push) / Moves(sample);
            }

            // The smallest angle at which a sample leaves a collider, the capsule of the body or the
            // outer side of the skirt, and the clearance the contact band keeps: none for a sample
            // outside the band as the bone hangs, else advanced toward where it first leaves and
            // found there by a secant step, taken in the share the swing moves it out of the collider
            // there and less and less toward the largest swing. The sample lies at a point as the bone
            // hangs, its cloth within it by a share.
            public float ExitAngle(int sample, int collider, float3 hangingPoint, float hangingWithin, NativeArray<ClothChainData> chains,
                NativeArray<ClothParticle> particles, NativeArray<ClothCapsule> capsules, NativeArray<float> radii, NativeArray<float> margins,
                NativeArray<float3> followed, NativeList<Panel> surface)
            {
                var hangingDepth = HangingDepth(sample, collider, hangingPoint, hangingWithin, capsules, radii, margins, surface);

                // The springs let a sample lie as deep as it lies in the target pose.
                var allowed = Targets.IsCreated && hangingDepth > -Band
                    ? TargetDepth(sample, collider, chains, particles, capsules, radii, margins)
                    : 0f;
                hangingDepth -= allowed;
                var bandDepth = BandDepth(hangingDepth);
                if (bandDepth <= 0f)
                {
                    return 0f;
                }

                var moves = Moves(sample);
                var clearance = bandDepth - hangingDepth;
                var largest = math.radians(MaxSwingDegrees);
                var before = 0f;
                var beforeDepth = bandDepth;
                var angle = 0f;
                var depth = bandDepth;
                for (var step = 0; step < AdvanceSteps && angle < largest; step++)
                {
                    before = angle;
                    beforeDepth = depth;
                    angle = math.min(angle + math.max(depth, 0f) / (AdvanceSafety * moves), largest);
                    depth = DepthAt(angle, sample, collider, chains, particles, capsules, radii, margins, followed, surface) - allowed + clearance;
                }

                // The last steps fall short where the sample leaves; a secant step through them reaches
                // it, but no farther than a few of them.
                if (depth > 0f && beforeDepth > depth)
                {
                    angle = math.min(angle + math.min(depth * (angle - before) / (beforeDepth - depth), 4f * (angle - before)), largest);
                }

                math.sincos(angle, out var sin, out var cos);
                var along = math.saturate(math.dot(OutOf(angle, sample, collider, chains, particles, capsules, followed, surface),
                    Side * cos - Direction * sin) / ExitAlong);
                var fade = math.saturate((largest - angle) / math.radians(SwingFadeDegrees));
                return angle * along * along * (3f - 2f * along) * fade * fade * (3f - 2f * fade);
            }

            // How deep a sample lies in a collider where the target pose lays the chains, or 0 outside.
            private float TargetDepth(int sample, int collider, NativeArray<ClothChainData> chains, NativeArray<ClothParticle> particles,
                NativeArray<ClothCapsule> capsules, NativeArray<float> radii, NativeArray<float> margins)
            {
                var particle = Chain.ParticleStart + Index;
                if (!SampleAt(ChainStart, Chain, Index, sample, Targets[particle], Targets[particle + 1], chains, Targets, 0, particles, Scale,
                        out var point, out var within))
                {
                    return 0f;
                }

                var depth = collider == SurfaceCollider
                    ? SurfaceDepth(TargetSurface, Hips, Up, point, LayerGap * Scale + within)
                    : Depth(capsules[CapsuleStart + collider], radii, point, margins[Row + sample * CapsuleCount + collider] * Scale);
                return math.max(depth, 0f);
            }

            // The way out of a collider from a sample when the bone swings by an angle: away from a
            // capsule's axis, or away from the hips' upright axis for the outer side of a skirt.
            private float3 OutOf(float angle, int sample, int collider, NativeArray<ClothChainData> chains,
                NativeArray<ClothParticle> particles, NativeArray<ClothCapsule> capsules, NativeArray<float3> followed,
                NativeList<Panel> surface)
            {
                SampleAt(ChainStart, Chain, Index, sample, Start, End(angle), chains, followed, FollowedOffset, particles, Scale, out var point,
                    out _);
                if (collider == SurfaceCollider)
                {
                    var flat = point - Hips;
                    return ClothMath.Normalized(flat - Up * math.dot(flat, Up));
                }

                var capsule = capsules[CapsuleStart + collider];
                var away = point - ClothMath.Closest(point, capsule.A, capsule.B);
                return math.length(away) > 1e-6f ? away / math.length(away) : capsule.AxisNormal;
            }

            // How deep a sample lies in a collider as the bone hangs, at a point with its cloth within it
            // by a share; from a capsule whose widest radius keeps it out of the contact band, no
            // deeper than that, found without the capsule's radius toward it.
            private float HangingDepth(int sample, int collider, float3 point, float within, NativeArray<ClothCapsule> capsules,
                NativeArray<float> radii, NativeArray<float> margins, NativeList<Panel> surface)
            {
                if (collider == SurfaceCollider)
                {
                    return SurfaceDepth(surface, Hips, Up, point, LayerGap * Scale + within);
                }

                var capsule = capsules[CapsuleStart + collider];
                var margin = margins[Row + sample * CapsuleCount + collider] * Scale;
                var away = point - ClothMath.Closest(point, capsule.A, capsule.B);
                var distance = math.length(away);
                var widest = capsule.Widest + margin - distance;
                return widest <= -Band ? widest : RadiusToward(capsule, radii, away) + margin - distance;
            }

            // How deep a sample lies in a collider when the bone swings by an angle.
            private float DepthAt(float angle, int sample, int collider, NativeArray<ClothChainData> chains,
                NativeArray<ClothParticle> particles, NativeArray<ClothCapsule> capsules, NativeArray<float> radii,
                NativeArray<float> margins, NativeArray<float3> followed, NativeList<Panel> surface)
            {
                SampleAt(ChainStart, Chain, Index, sample, Start, End(angle), chains, followed, FollowedOffset, particles, Scale, out var point,
                    out var within);
                if (collider == SurfaceCollider)
                {
                    return SurfaceDepth(surface, Hips, Up, point, LayerGap * Scale + within);
                }

                return Depth(capsules[CapsuleStart + collider], radii, point, margins[Row + sample * CapsuleCount + collider] * Scale);
            }
        }

        // Both triangles of a skirt panel share a height interval. The layer rays
        // are perpendicular to the hips' axis, including on a fallen body.
        private struct Panel
        {
            public float3 A0;
            public float3 A1;
            public float3 B0;
            public float3 B1;
            public float Low;
            public float High;

            public Panel(float3 a0, float3 a1, float3 b0, float3 b1, float3 hips, float3 up)
            {
                A0 = a0;
                A1 = a1;
                B0 = b0;
                B1 = b1;
                var heights = new float4(math.dot(a0 - hips, up), math.dot(a1 - hips, up),
                    math.dot(b0 - hips, up), math.dot(b1 - hips, up));
                var min = math.cmin(heights);
                var max = math.cmax(heights);
                var padding = 2f * CrossingSlack * (max - min) + 1e-4f;
                Low = min - padding;
                High = max + padding;
            }
        }

        // The outer side of a robe's skirt: its chains' particles moved out by the cloth's reach
        // beyond them, the way each chain faces, joined in triangles to the next chain around.
        private static void BuildSurface(int chainStart, int chainCount, float scale, in ClothLegs legs, float3 up,
            NativeArray<ClothCapsule> capsules, int capsuleStart, NativeArray<int> frameCapsules, NativeArray<ClothChainData> chains,
            NativeArray<ClothParticle> particles, NativeArray<float3> positions, NativeList<Panel> surface)
        {
            surface.Clear();
            surface.Capacity = math.max(surface.Capacity, chainCount * 3);
            for (var chainIndex = 0; chainIndex < chainCount; chainIndex++)
            {
                var chain = chains[chainStart + chainIndex];
                if (chain.Kind != ClothKind.Skirt || !chain.ReachKnown || chain.Right < 0)
                {
                    continue;
                }

                var next = chains[chainStart + chain.Right];
                if (!next.ReachKnown)
                {
                    continue;
                }

                var outward = Outward(chain, legs, capsules, capsuleStart, frameCapsules[chainStart + chainIndex]);
                var nextOutward = Outward(next, legs, capsules, capsuleStart, frameCapsules[chainStart + chain.Right]);
                var count = math.min(chain.BoneCount, next.BoneCount);
                for (var index = 0; index < count; index++)
                {
                    var a = chain.ParticleStart + index;
                    var b = next.ParticleStart + index;
                    if (!particles[a].HasCloth || !particles[a + 1].HasCloth || !particles[b].HasCloth || !particles[b + 1].HasCloth)
                    {
                        continue;
                    }

                    var a0 = positions[a] + outward * (particles[a].Beyond * scale);
                    var a1 = positions[a + 1] + outward * (particles[a + 1].Beyond * scale);
                    var b0 = positions[b] + nextOutward * (particles[b].Beyond * scale);
                    var b1 = positions[b + 1] + nextOutward * (particles[b + 1].Beyond * scale);
                    surface.Add(new Panel(a0, a1, b0, b1, legs.Hips, up));
                }
            }
        }

        // How far a point lies inside the outer side of a skirt and a gap, seen from the hips'
        // upright axis at its height: the farthest crossing of the way out through it beyond the
        // point; no depth where nothing crosses.
        private static float SurfaceDepth(NativeList<Panel> surface, float3 hips, float3 up, float3 point, float gap)
        {
            var height = math.dot(point - hips, up);
            var axis = hips + up * height;
            var way = point - axis;
            var radius = math.length(way);
            if (radius < 1e-6f)
            {
                return NoDepth;
            }

            var outward = way / radius;
            var farthest = NoDepth;
            for (var index = 0; index < surface.Length; index++)
            {
                var panel = surface[index];
                if (height < panel.Low || height > panel.High)
                {
                    continue;
                }

                if (Crossing(axis, outward, panel.A0, panel.B0, panel.B1, out var distance))
                {
                    farthest = math.max(farthest, distance);
                }

                if (Crossing(axis, outward, panel.A0, panel.B1, panel.A1, out distance))
                {
                    farthest = math.max(farthest, distance);
                }
            }

            return farthest > NoDepth ? farthest + gap - radius : NoDepth;
        }

        // A ray that passes this close to a triangle's edge, in its share of the triangle, crosses it,
        // so a ray along the seam of two triangles crosses both rather than slip between them.
        private const float CrossingSlack = 1e-4f;

        // Where a ray from an origin crosses a triangle, as a distance along its unit direction.
        private static bool Crossing(float3 origin, float3 direction, float3 a, float3 b, float3 c, out float distance)
        {
            distance = 0f;
            var edge1 = b - a;
            var edge2 = c - a;
            var p = math.cross(direction, edge2);
            var determinant = math.dot(edge1, p);
            if (math.abs(determinant) < 1e-12f)
            {
                return false;
            }

            var t = origin - a;
            var u = math.dot(t, p) / determinant;
            if (u < -CrossingSlack || u > 1f + CrossingSlack)
            {
                return false;
            }

            var q = math.cross(t, edge1);
            var v = math.dot(direction, q) / determinant;
            if (v < -CrossingSlack || u + v > 1f + CrossingSlack)
            {
                return false;
            }

            distance = math.dot(edge2, q) / determinant;
            return distance > 0f;
        }
    }
}
