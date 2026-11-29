using System;

namespace BetterJoyForCemu;

public class MadgwickAHRS
{
    public float SamplePeriod { get; set; }
    public float Beta { get; set; }
    public float[] Quaternion { get; set; }
    public float[] old_pitchYawRoll { get; set; }

    public MadgwickAHRS(float samplePeriod) : this(samplePeriod, 1f) { }

    public MadgwickAHRS(float samplePeriod, float beta)
    {
        SamplePeriod = samplePeriod;
        Beta = beta;
        Quaternion = new float[4] { 1f, 0f, 0f, 0f };
        old_pitchYawRoll = new float[3];
    }

    public void Reset()
    {
        Quaternion[0] = 1f;
        Quaternion[1] = 0f;
        Quaternion[2] = 0f;
        Quaternion[3] = 0f;
        Array.Clear(old_pitchYawRoll, 0, old_pitchYawRoll.Length);
    }

    public void Update(float gx, float gy, float gz, float ax, float ay, float az)
    {
        if (float.IsNaN(gx) || float.IsNaN(gy) || float.IsNaN(gz) ||
            float.IsNaN(ax) || float.IsNaN(ay) || float.IsNaN(az))
        {
            return;
        }

        float q1 = Quaternion[0], q2 = Quaternion[1], q3 = Quaternion[2], q4 = Quaternion[3];
        float _2q1 = 2f * q1, _2q2 = 2f * q2, _2q3 = 2f * q3, _2q4 = 2f * q4;
        float _4q1 = 4f * q1, _4q2 = 4f * q2, _4q3 = 4f * q3;
        float _8q2 = 8f * q2, _8q3 = 8f * q3;
        float q1q1 = q1 * q1, q2q2 = q2 * q2, q3q3 = q3 * q3, q4q4 = q4 * q4;

        float norm = (float)Math.Sqrt(ax * ax + ay * ay + az * az);
        if (norm == 0f || float.IsNaN(norm)) return;
        norm = 1f / norm;
        ax *= norm;
        ay *= norm;
        az *= norm;

        float s1 = _4q1 * q3q3 + _2q3 * ax + _4q1 * q2q2 - _2q2 * ay;
        float s2 = _4q2 * q4q4 - _2q4 * ax + 4f * q1q1 * q2 - _2q1 * ay - _4q2 + _8q2 * q2q2 + _8q2 * q3q3 + _4q2 * az;
        float s3 = 4f * q1q1 * q3 + _2q1 * ax + _4q3 * q4q4 - _2q4 * ay - _4q3 + _8q3 * q2q2 + _8q3 * q3q3 + _4q3 * az;
        float s4 = 4f * q2q2 * q4 - _2q2 * ax + 4f * q3q3 * q4 - _2q3 * ay;

        float sNorm = (float)Math.Sqrt(s1 * s1 + s2 * s2 + s3 * s3 + s4 * s4);
        if (sNorm == 0f || float.IsNaN(sNorm)) return;
        sNorm = 1f / sNorm;
        s1 *= sNorm; s2 *= sNorm; s3 *= sNorm; s4 *= sNorm;

        float qDot1 = 0.5f * (-q2 * gx - q3 * gy - q4 * gz) - Beta * s1;
        float qDot2 = 0.5f * (q1 * gx + q3 * gz - q4 * gy) - Beta * s2;
        float qDot3 = 0.5f * (q1 * gy - q2 * gz + q4 * gx) - Beta * s3;
        float qDot4 = 0.5f * (q1 * gz + q2 * gy - q3 * gx) - Beta * s4;

        q1 += qDot1 * SamplePeriod;
        q2 += qDot2 * SamplePeriod;
        q3 += qDot3 * SamplePeriod;
        q4 += qDot4 * SamplePeriod;

        float qNorm = (float)Math.Sqrt(q1 * q1 + q2 * q2 + q3 * q3 + q4 * q4);
        if (qNorm == 0f || float.IsNaN(qNorm)) return;
        qNorm = 1f / qNorm;
        Quaternion[0] = q1 * qNorm;
        Quaternion[1] = q2 * qNorm;
        Quaternion[2] = q3 * qNorm;
        Quaternion[3] = q4 * qNorm;
    }

    public float[] GetEulerAngles()
    {
        float q1 = Quaternion[0], q2 = Quaternion[1], q3 = Quaternion[2], q4 = Quaternion[3];
        float q2q2 = q2 * q2, q3q3 = q3 * q3, q4q4 = q4 * q4;
        float sinp = Math.Clamp(2f * (q1 * q3 - q4 * q2), -1f, 1f);
        float[] cur = new float[3];
        cur[0] = (float)Math.Asin(sinp);
        cur[1] = (float)Math.Atan2(2f * (q1 * q4 + q2 * q3), 1f - 2f * (q3q3 + q4q4));
        cur[2] = (float)Math.Atan2(2f * (q1 * q2 + q3 * q4), 1f - 2f * (q2q2 + q3q3));

        float[] ret = new float[6];
        Array.Copy(cur, ret, 3);
        Array.Copy(old_pitchYawRoll, 0, ret, 3, 3);
        old_pitchYawRoll = cur;
        return ret;
    }
}
