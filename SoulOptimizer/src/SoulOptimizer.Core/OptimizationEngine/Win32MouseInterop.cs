using System.Runtime.InteropServices;

namespace SoulOptimizer.Core.OptimizationEngine;

public static class Win32MouseInterop
{
    private const uint SPI_SETMOUSE = 0x0004;
    private const uint SPIF_UPDATEINIFILE = 0x01;
    private const uint SPIF_SENDCHANGE = 0x02;

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SystemParametersInfo(uint uiAction, uint uiParam, int[] pvParam, uint fWinIni);

    public static bool ApplyMouseAccelerationLive(int threshold1, int threshold2, int speed)
    {
        try
        {
            int[] mouseParams = [threshold1, threshold2, speed];
            return SystemParametersInfo(SPI_SETMOUSE, 0, mouseParams, SPIF_UPDATEINIFILE | SPIF_SENDCHANGE);
        }
        catch
        {
            return false;
        }
    }
}
