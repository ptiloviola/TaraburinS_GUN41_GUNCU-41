using UnityEngine;

namespace WolfPack.Movement
{
    public static class Geometry2D
    {
        private const float MinBoxAxisScale = 0.01f;
        private const float CenterSignThreshold = 0.02f;
        private const float DepenetrationSkinWidth = 0.015f;
        private const float SegmentDegeneracyEpsilon = 1e-6f;

        public static bool PushPointOutOfOrientedBoxXZ(
            Transform boxTransform,
            Vector3 boxHalfExtents,
            Vector3 point,
            float objectRadius,
            Vector3 velocityHint,
            out Vector3 pushVector)
        {
            pushVector = Vector3.zero;
            Vector3 localPos = boxTransform.InverseTransformPoint(point);

            Vector3 lossyScale = boxTransform.lossyScale;
            float scaleX = Mathf.Max(MinBoxAxisScale, Mathf.Abs(lossyScale.x));
            float scaleZ = Mathf.Max(MinBoxAxisScale, Mathf.Abs(lossyScale.z));

            float halfX = boxHalfExtents.x + objectRadius / scaleX;
            float halfZ = boxHalfExtents.z + objectRadius / scaleZ;

            if (Mathf.Abs(localPos.x) >= halfX || Mathf.Abs(localPos.z) >= halfZ)
            {
                return false;
            }

            float penXWorld = (halfX - Mathf.Abs(localPos.x)) * scaleX;
            float penZWorld = (halfZ - Mathf.Abs(localPos.z)) * scaleZ;

            Vector3 localVel = boxTransform.InverseTransformDirection(velocityHint);
            Vector3 localPush;

            if (penXWorld < penZWorld)
            {
                float signX = Mathf.Abs(localPos.x) > CenterSignThreshold
                    ? (localPos.x >= 0f ? 1f : -1f)
                    : (localVel.x >= 0f ? 1f : -1f);

                localPush = new Vector3(signX * (halfX - Mathf.Abs(localPos.x) + DepenetrationSkinWidth / scaleX), 0f, 0f);
            }
            else
            {
                float signZ = Mathf.Abs(localPos.z) > CenterSignThreshold
                    ? (localPos.z >= 0f ? 1f : -1f)
                    : (localVel.z >= 0f ? 1f : -1f);

                localPush = new Vector3(0f, 0f, signZ * (halfZ - Mathf.Abs(localPos.z) + DepenetrationSkinWidth / scaleZ));
            }

            pushVector = boxTransform.TransformVector(localPush);
            pushVector.y = 0f;
            return true;
        }

        public static void ClosestPointsBetweenSegmentsXZ(
            Vector3 p1,
            Vector3 q1,
            Vector3 p2,
            Vector3 q2,
            out Vector3 closest1,
            out Vector3 closest2)
        {
            float d1x = q1.x - p1.x;
            float d1z = q1.z - p1.z;
            float d2x = q2.x - p2.x;
            float d2z = q2.z - p2.z;
            float rx = p1.x - p2.x;
            float rz = p1.z - p2.z;

            float a = d1x * d1x + d1z * d1z;
            float e = d2x * d2x + d2z * d2z;
            float f = d2x * rx + d2z * rz;

            float s;
            float t;

            if (a <= SegmentDegeneracyEpsilon && e <= SegmentDegeneracyEpsilon)
            {
                s = 0f;
                t = 0f;
            }
            else if (a <= SegmentDegeneracyEpsilon)
            {
                s = 0f;
                t = Mathf.Clamp01(f / e);
            }
            else
            {
                float c = d1x * rx + d1z * rz;
                if (e <= SegmentDegeneracyEpsilon)
                {
                    t = 0f;
                    s = Mathf.Clamp01(-c / a);
                }
                else
                {
                    float b = d1x * d2x + d1z * d2z;
                    float denom = a * e - b * b;

                    s = denom > SegmentDegeneracyEpsilon
                        ? Mathf.Clamp01((b * f - c * e) / denom)
                        : 0f;

                    t = (b * s + f) / e;

                    if (t < 0f)
                    {
                        t = 0f;
                        s = Mathf.Clamp01(-c / a);
                    }
                    else if (t > 1f)
                    {
                        t = 1f;
                        s = Mathf.Clamp01((b - c) / a);
                    }
                }
            }

            closest1 = new Vector3(p1.x + d1x * s, 0f, p1.z + d1z * s);
            closest2 = new Vector3(p2.x + d2x * t, 0f, p2.z + d2z * t);
        }
    }
}
