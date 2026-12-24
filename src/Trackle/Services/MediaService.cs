using System.Runtime.InteropServices;
using Trackle.Interop;

namespace Trackle.Services;

public sealed class MediaService
{
    public void PreviousTrack() => SendMediaKey(NativeMethods.VK_MEDIA_PREV_TRACK);

    public void PlayPause() => SendMediaKey(NativeMethods.VK_MEDIA_PLAY_PAUSE);

    public void NextTrack() => SendMediaKey(NativeMethods.VK_MEDIA_NEXT_TRACK);

    private static void SendMediaKey(ushort virtualKey)
    {
        var inputs = new NativeMethods.INPUT[2];
        inputs[0] = new NativeMethods.INPUT
        {
            type = NativeMethods.INPUT_KEYBOARD,
            U = new NativeMethods.InputUnion
            {
                ki = new NativeMethods.KEYBDINPUT
                {
                    wVk = virtualKey,
                    dwFlags = NativeMethods.KEYEVENTF_EXTENDEDKEY
                }
            }
        };
        inputs[1] = new NativeMethods.INPUT
        {
            type = NativeMethods.INPUT_KEYBOARD,
            U = new NativeMethods.InputUnion
            {
                ki = new NativeMethods.KEYBDINPUT
                {
                    wVk = virtualKey,
                    dwFlags = NativeMethods.KEYEVENTF_EXTENDEDKEY | NativeMethods.KEYEVENTF_KEYUP
                }
            }
        };

        _ = NativeMethods.SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<NativeMethods.INPUT>());
    }
}

