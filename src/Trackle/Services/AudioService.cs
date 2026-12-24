using NAudio.CoreAudioApi;

namespace Trackle.Services;

public sealed class AudioService : IDisposable
{
    private readonly object _sync = new();
    private MMDeviceEnumerator? _enumerator;
    private MMDevice? _defaultDevice;
    private bool _disposed;

    public AudioService()
    {
        _enumerator = new MMDeviceEnumerator();
        RefreshDevice();
    }

    public void RefreshDevice()
    {
        lock (_sync)
        {
            if (_disposed || _enumerator == null)
            {
                return;
            }

            try
            {
                _defaultDevice?.Dispose();
                _defaultDevice = _enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            }
            catch
            {
                _defaultDevice = null;
            }
        }
    }

    public (float Volume, bool IsMuted, bool IsAvailable) GetState()
    {
        lock (_sync)
        {
            if (_defaultDevice == null)
            {
                RefreshDevice();
            }

            if (_defaultDevice == null)
            {
                return (0f, false, false);
            }

            try
            {
                var endpoint = _defaultDevice.AudioEndpointVolume;
                return (endpoint.MasterVolumeLevelScalar, endpoint.Mute, true);
            }
            catch
            {
                RefreshDevice();
                if (_defaultDevice == null)
                {
                    return (0f, false, false);
                }

                try
                {
                    var endpoint = _defaultDevice.AudioEndpointVolume;
                    return (endpoint.MasterVolumeLevelScalar, endpoint.Mute, true);
                }
                catch
                {
                    return (0f, false, false);
                }
            }
        }
    }

    public void SetVolume(float level)
    {
        float clamped = Math.Clamp(level, 0.0f, 1.0f);
        lock (_sync)
        {
            if (_defaultDevice == null)
            {
                RefreshDevice();
            }

            if (_defaultDevice == null)
            {
                return;
            }

            try
            {
                var endpoint = _defaultDevice.AudioEndpointVolume;
                endpoint.MasterVolumeLevelScalar = clamped;
                if (clamped > 0.005f && endpoint.Mute)
                {
                    endpoint.Mute = false;
                }
            }
            catch
            {
                RefreshDevice();
            }
        }
    }

    public bool ToggleMute()
    {
        lock (_sync)
        {
            if (_defaultDevice == null)
            {
                RefreshDevice();
            }

            if (_defaultDevice == null)
            {
                return false;
            }

            try
            {
                var endpoint = _defaultDevice.AudioEndpointVolume;
                bool next = !endpoint.Mute;
                endpoint.Mute = next;
                return next;
            }
            catch
            {
                return false;
            }
        }
    }

    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _defaultDevice?.Dispose();
            _defaultDevice = null;
            _enumerator?.Dispose();
            _enumerator = null;
        }
    }
}

