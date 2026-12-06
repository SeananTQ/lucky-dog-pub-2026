#if DEBUG
using System;
using Godot;

namespace LuckyDogRise;

public partial class BlindBoxRegressionSmokeRunner : Node
{
    public override void _Ready()
    {
        try
        {
            if (Array.Exists(OS.GetCmdlineUserArgs(), argument => argument == "--developer-launcher-smoke"))
                DeveloperLauncherRegressionSmoke.Run(this);
            else
                BlindBoxRegressionSmoke.Run();
            GetTree().Quit();
        }
        catch (Exception error)
        {
            GD.PushError(error.ToString());
            GetTree().Quit(1);
        }
    }
}
#endif
