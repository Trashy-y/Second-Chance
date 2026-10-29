using System;
using System.IO;
using RoR2;
using UnityEngine;
namespace SecondChance
{
    public sealed partial class SecondChancePlugin
    {
        [ConCommand(commandName="sc_floor_contrast",flags=ConVarFlags.SenderMustBeServer,
            helpText="Debug: compare native floor emission, 0 to 0.5 (default 0.25). Does not change geometry or opacity.")]
        private static void CCFloorContrast(ConCommandArgs args)
        {
            if(_instance==null || !Run.instance || Run.instance.participatingPlayerCount!=1 || args.Count!=1)return;
            if(!float.TryParse(args[0],System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out float value) ||
                float.IsNaN(value) || float.IsInfinity(value) || value<0 || value>0.5f)return;
            _instance._minimapFloorEmission=value;
            _instance.ApplyMinimapVisualStyle();
            Debug.Log("[MINIMAP] Floor contrast emission: "+value.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
        private FrameTimingCapture _frameCapture;
        private string _frameCaptureLabel,_frameCaptureMode;
        private bool _frameCaptureModeChanged;
        private string FrameCaptureMode()=>!_minimapEnabled.Value?"off":_minimapHolographicStyle?"native":"legacy";
        private void UpdateFrameCapture()
        {
            if(_frameCapture==null)return;
            try
            {
                _frameCaptureModeChanged|=FrameCaptureMode()!=_frameCaptureMode;
                _frameCapture.Add(Time.unscaledDeltaTime*1000f);
                if(!_frameCapture.Complete)return;
                var report=_frameCapture.Finish();_frameCapture=null;
                report.label=_frameCaptureLabel;report.version=PluginVersion;report.mode=_frameCaptureMode;report.modeChanged=_frameCaptureModeChanged;
                string file=System.IO.Path.Combine(BepInEx.Paths.BepInExRootPath,"SecondChance-frames-"+report.label+".json");
                File.WriteAllText(file,JsonUtility.ToJson(report,true));
                Logger.LogInfo("[PROFILE] "+report.label+" "+report.mode+": mean "+report.meanMs.ToString("F2")+"ms, p95 "+report.p95Ms.ToString("F2")+"ms, p99 "+report.p99Ms.ToString("F2")+"ms; mode changed="+report.modeChanged+". "+file);
            }
            catch(Exception ex){_frameCapture=null;Logger.LogWarning("[PROFILE] Capture stopped: "+ex.Message);}
        }
        [ConCommand(commandName="sc_profile_frames",flags=ConVarFlags.SenderMustBeServer,
            helpText="Debug: capture1200 frame intervals after120 warmup frames. Usage: sc_profile_frames label")]
        private static void CCProfileFrames(ConCommandArgs args)
        {
            if(_instance==null || !Run.instance || Run.instance.participatingPlayerCount!=1)return;
            if(_instance._frameCapture!=null){Debug.Log("[PROFILE] A capture is already running.");return;}
            string label=args.Count>0?args[0]:"sample";
            if(label.Length>48 || label.Length==0){Debug.Log("[PROFILE] Label must be1–48 letters/digits/underscore/hyphen.");return;}
            foreach(char c in label)if(!char.IsLetterOrDigit(c) && c!='_' && c!='-'){Debug.Log("[PROFILE] Invalid label.");return;}
            _instance._frameCaptureLabel=label;_instance._frameCaptureMode=_instance.FrameCaptureMode();_instance._frameCaptureModeChanged=false;
            _instance._frameCapture=new FrameTimingCapture();
            Debug.Log("[PROFILE] Capture started. Close console and leave game foreground; avoid screenshots until completion.");
        }
    }
}
