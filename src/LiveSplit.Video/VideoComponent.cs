using System;
using System.Drawing;
using System.Windows.Forms;
using System.Xml;
using LibVLCSharp.Shared;

using LiveSplit.Model;
using LiveSplit.UI.Components;
using LibVLCSharp.WinForms;

namespace LiveSplit.Video;

public class VideoComponent : ControlComponent
{
    public VideoSettings Settings { get; set; }
    public LiveSplitState State { get; set; }
    public System.Timers.Timer PlaybackTimer { get; set; }
    public System.Timers.Timer SynchronizeTimer { get; set; }

    private class VLCErrorException : Exception { }

    protected string OldMRL { get; set; }

    public override string ComponentName => "Video";

    public override float HorizontalWidth => Settings.Width;

    public override float MinimumHeight => 10;

    public override float VerticalHeight => Settings.Height;

    public override float MinimumWidth => 10;

    public VideoView VLC { get; set; }
    public MediaPlayer mp;
    public LibVLC libVLC;
    public bool Initialized { get; set; }

    public VideoComponent(LiveSplitState state)
        : this(state, CreateVLCControl())
    { }

    public VideoComponent(LiveSplitState state, VideoView vlc)
        : base(state, vlc, ex => ErrorCallback(state.Form, ex))
    {
        Settings = new VideoSettings();
        State = state;
        VLC = vlc;
        libVLC = new LibVLC();
        mp = new MediaPlayer(libVLC);
        VLC.MediaPlayer = mp;
        VLC.MediaPlayer.Playing += handle_PlayingEvent;

        state.OnReset += state_OnReset;
        state.OnStart += state_OnStart;
        state.OnPause += state_OnPause;
        state.OnResume += state_OnResume;
    }

    private void handle_PlayingEvent(object sender, EventArgs e)
    {
        InvokeAsyncIfNeeded(() =>
        {
            lock (VLC)
            {
                VLC.MediaPlayer.Time = (long)(GetCurrentTime() + Settings.Offset).TotalMilliseconds;
            }
        });
        Synchronize();
    }

    private static void ErrorCallback(Form form, Exception ex)
    {
        string requiredBits = Environment.Is64BitProcess ? "64" : "32";
        MessageBox.Show(form, "VLC Media Player 3.0.x (" + requiredBits + "-bit) along with the ActiveX Plugin need to be installed for the Video Component to work.", "Video Component Could Not Be Loaded", MessageBoxButtons.OK, MessageBoxIcon.Error);
    }

    private void state_OnResume(object sender, EventArgs e)
    {
        InvokeAsyncIfNeeded(() =>
        {
            lock (VLC)
            {
                VLC.MediaPlayer.Play();
            }
        });
    }

    private void state_OnPause(object sender, EventArgs e)
    {
        InvokeAsyncIfNeeded(() =>
        {
            lock (VLC)
            {
                VLC.MediaPlayer.Pause();
            }
        });
    }

    private void state_OnStart(object sender, EventArgs e)
    {
        if (Settings.Offset >= TimeSpan.Zero)
        {
            PlayVideo();
        }
        else
        {
            PlaybackTimer = new System.Timers.Timer(Settings.Offset.Negate().TotalMilliseconds);
            PlaybackTimer.Elapsed += (s, ev) =>
            {
                PlayVideo();
                PlaybackTimer.Enabled = false;
            };
            PlaybackTimer.Enabled = true;
        }
    }
        

    private void PlayVideo()
    {
        InvokeAsyncIfNeeded(() =>
        {
            lock (VLC)
            {
                VLC.MediaPlayer.Play();
            }
        });
    }

    public void Synchronize()
    {
        Synchronize(TimeSpan.Zero);
    }

    private TimeSpan GetCurrentTime()
    {
        return State.CurrentTime[TimingMethod.RealTime].Value;
    }

    public void Synchronize(TimeSpan offset)
    {
        if (SynchronizeTimer != null && SynchronizeTimer.Enabled)
        {
            SynchronizeTimer.Interval = 500;
        }

        SynchronizeTimer = new System.Timers.Timer(500);

        SynchronizeTimer.Elapsed += (s, ev) =>
        {
            InvokeAsyncIfNeeded(() =>
            {
                lock (VLC)
                {
                    // If the run has ended just let the video play out.  Otherwise we'll loop the video starting at the end time of the run if this is a PB.
                    if (State.CurrentPhase == TimerPhase.Ended)
                    {
                        SynchronizeTimer.Enabled = false;
                        return;
                    }

                    if (VLC.MediaPlayer.IsPlaying)
                    {
                        TimeSpan currentTime = GetCurrentTime();
                        double delta = VLC.MediaPlayer.Time - (currentTime + offset + Settings.Offset).TotalMilliseconds;
                        if (Math.Abs(delta) > 166)
                        {
                            VLC.MediaPlayer.Time = (long)(currentTime + offset + Settings.Offset).TotalMilliseconds;
                        }
                    }
                }
            });
            // Run once soon after playback, then less often after that.
            if (SynchronizeTimer.Interval <= 500) {
                SynchronizeTimer.Interval = 60000;
            }
        };

        SynchronizeTimer.Enabled = true;
    }

    private void state_OnReset(object sender, TimerPhase e)
    {
        InvokeAsyncIfNeeded(() =>
        {
            lock (VLC)
            {
                VLC.MediaPlayer.Stop();
            }
        });
    }

    private static VideoView CreateVLCControl()
    {
        var vlc = new VideoView();
        var resources = new System.ComponentModel.ComponentResourceManager(typeof(ComponentHostForm));
        ((System.ComponentModel.ISupportInitialize)vlc).BeginInit();
        vlc.Enabled = true;
        vlc.Name = "vlc";
        ((System.ComponentModel.ISupportInitialize)vlc).EndInit();

        return vlc;
    }

    public override Control GetSettingsControl(UI.LayoutMode mode)
    {
        Settings.Mode = mode;
        return Settings;
    }

    public override XmlNode GetSettings(XmlDocument document)
    {
        return Settings.GetSettings(document);
    }

    public override void SetSettings(XmlNode settings)
    {
        Settings.SetSettings(settings);
    }

    private void DisposeIfError()
    {
        if (ErrorWithControl && !VLC.IsDisposed)
        {
            Dispose();
            throw new VLCErrorException();
        }
    }

    public override void DrawVertical(Graphics g, LiveSplitState state, float width, Region clipRegion)
    {
        base.DrawVertical(g, state, width, clipRegion);
        DisposeIfError();
    }

    public override void DrawHorizontal(Graphics g, LiveSplitState state, float height, Region clipRegion)
    {
        base.DrawHorizontal(g, state, height, clipRegion);
        DisposeIfError();
    }

    public override void Update(UI.IInvalidator invalidator, LiveSplitState state, float width, float height, UI.LayoutMode mode)
    {
        if (!VLC.IsDisposed)
        {
            base.Update(invalidator, state, width, height, mode);

            if (!Initialized)
            {
                Control.Visible = !Control.Created;
                Initialized = Control.Created;
            }
            else
            {
                if (VLC != null && OldMRL != Settings.MRL && !string.IsNullOrEmpty(Settings.MRL))
                {
                    InvokeAsyncIfNeeded(() =>
                    {
                        lock (VLC)
                        {
                            VLC.MediaPlayer.Media = new Media(libVLC, new Uri(Settings.MRL));
                            if (!Control.Visible)
                            {
                                Control.Visible = true;
                            }
                        }
                    });
                }

                OldMRL = Settings.MRL;
            }
        }
    }

    public override void Dispose()
    {
        base.Dispose();

        State.OnReset -= state_OnReset;
        State.OnStart -= state_OnStart;
        State.OnPause -= state_OnPause;
        State.OnResume -= state_OnResume;
        SynchronizeTimer?.Dispose();
    }

    private void InvokeAsyncIfNeeded(Action x)
    {
        if (Form != null && Form.InvokeRequired)
        {
            Form.BeginInvoke(x);
        }
        else
        {
            x();
        }
    }

    public int GetSettingsHashCode()
    {
        return Settings.GetSettingsHashCode();
    }
}
