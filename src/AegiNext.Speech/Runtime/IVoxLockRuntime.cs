namespace AegiNext.Speech;

public interface IVoxLockRuntime
{
    bool Enroll(float[] reference);
    float[] Isolate(float[] mixture);
}
