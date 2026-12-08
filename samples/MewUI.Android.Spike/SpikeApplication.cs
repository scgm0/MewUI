using Android.App;
using Android.Util;

namespace MewUISpike;

[Application(Label = "MewUI Spike")]
public sealed class SpikeApplication : Application
{
    public SpikeApplication(nint handle, Android.Runtime.JniHandleOwnership transfer) : base(handle, transfer)
    {
    }

    public override void OnCreate()
    {
        base.OnCreate();
        Log.Info("MewUISpike", "application created");
    }
}
