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
        private FrameTimingCapture.LoadInfo _captureLoadStart;
        private float _nextCaptureLoadSample;
        private int _captureMonsterMin,_captureMonsterMax,_captureLoadSamples;
        private long _captureMonsterSum;
        private double _captureMapCpuTotal;
        private float _captureMapCpuMax;
        private int _captureMapCpuSamples;
        private string _viewCaptureLabel;
        private int _viewCaptureStep;
        private Stage _viewCaptureStage;
        private bool _viewCaptureEnabled,_viewCaptureExpanded;
        private float _viewCaptureBeginAt;
        private void RecordMapCpu(long started)
        {
            if(started==0)return;
            float ms=(float)((System.Diagnostics.Stopwatch.GetTimestamp()-started)*1000.0/System.Diagnostics.Stopwatch.Frequency);
            _captureMapCpuTotal+=ms;_captureMapCpuMax=Math.Max(_captureMapCpuMax,ms);_captureMapCpuSamples++;
        }
        private void RestoreViewCapture()
        {
            _viewCaptureLabel=null;_frameCapture=null;
            _minimapEnabled.Value=_viewCaptureEnabled;
            ApplyMinimapRuntimeState(_viewCaptureEnabled && !_minimapDisabledAfterError);
            var body=LocalUserManager.GetFirstLocalUser()?.cachedBody;
            if(body && !_minimapDisabledAfterError)SetMinimapView(_viewCaptureExpanded,body.footPosition);
        }
        private void AdvanceViewCapture()
        {
            if(_viewCaptureLabel==null)return;
            if(!Run.instance || Stage.instance!=_viewCaptureStage || _minimapDisabledAfterError)
            {RestoreViewCapture();Logger.LogWarning("[PROFILE] Paired capture aborted: stage/run or visual state changed.");return;}
            if(_frameCapture!=null || Time.unscaledTime<_viewCaptureBeginAt)return;
            if(_viewCaptureStep>=3){RestoreViewCapture();Logger.LogInfo("[PROFILE] Paired capture complete; original view restored.");return;}
            BeginFrameCapture(_viewCaptureLabel+new[]{"_off","_compact","_expanded"}[_viewCaptureStep]);
            _viewCaptureStep++;
        }
        private void PrepareNextViewCapture()
        {
            if(_viewCaptureLabel==null)return;
            if(_viewCaptureStep>=3)return;
            _minimapEnabled.Value=_viewCaptureStep!=0;
            var body=LocalUserManager.GetFirstLocalUser()?.cachedBody;
            if(body && _viewCaptureStep!=0)SetMinimapView(_viewCaptureStep==2,body.footPosition);
            ApplyMinimapRuntimeState(_minimapEnabled.Value);
            // Give the camera/index/upload queues time to settle before warmup.
            _viewCaptureBeginAt=Time.unscaledTime+12f;
        }
        private void BeginFrameCapture(string label)
        {
            _frameCaptureLabel=label;_frameCaptureMode=FrameCaptureMode();_frameCaptureModeChanged=false;
            _captureLoadStart=CaptureLoad();_nextCaptureLoadSample=0;
            _captureMonsterMin=int.MaxValue;_captureMonsterMax=0;_captureMonsterSum=0;_captureLoadSamples=0;
            _captureMapCpuTotal=0;_captureMapCpuMax=0;_captureMapCpuSamples=0;
            _frameCapture=new FrameTimingCapture();
        }
        private string FrameCaptureMode()=>!_minimapEnabled.Value?"off":(_minimapHolographicStyle?"native_":"legacy_")+(_minimapExpanded?"expanded":"compact");
        private FrameTimingCapture.LoadInfo CaptureLoad()
        {
            var run=Run.instance;var body=LocalUserManager.GetFirstLocalUser()?.cachedBody;
            var info=new FrameTimingCapture.LoadInfo{version=PluginVersion,utc=DateTime.UtcNow.ToString("o"),view=FrameCaptureMode(),
                scene=SceneInfo.instance && SceneInfo.instance.sceneDef?SceneInfo.instance.sceneDef.baseSceneName:"unknown",
                stage=run?run.stageClearCount+1:0,stageClearCount=run?run.stageClearCount:0,runSeconds=run?run.GetRunStopwatch():0,
                difficulty=run?run.selectedDifficulty.ToString():"unknown",difficultyCoefficient=run?run.difficultyCoefficient:0,
                ambientLevel=run?run.ambientLevel:0,playerLevel=body?body.level:0,
                monsters=TeamComponent.GetTeamMembers(TeamIndex.Monster).Count,voidMonsters=TeamComponent.GetTeamMembers(TeamIndex.Void).Count,
                lunarMonsters=TeamComponent.GetTeamMembers(TeamIndex.Lunar).Count,zoom=_minimapCamera?_minimapCamera.orthographicSize:0,
                panelWidth=_minimapPanelObject?_minimapPanelObject.GetComponent<RectTransform>().rect.width:0,
                sourceFaces=_nativeTerrainContours.SourceFaces,displayFaces=_nativeTerrainContours.VisibleSurfaceCount,
                renderPages=_minimapSurfaceRenderer?.PageCount??0,pendingPages=_minimapSurfaceRenderer?.PendingPages??0,pendingCells=_nativeTerrainContours.PendingSurfaceCells};
            if(body && body.inventory)foreach(var item in body.inventory.itemAcquisitionOrder){int count=body.inventory.GetItemCountPermanent(item);info.inventoryItems+=count;if(count>0)info.inventoryTypes++;}
            var interactables=InterfaceInstanceTracker<IInteractable>.GetInstancesList();
            if(interactables!=null)foreach(var target in interactables){var component=target as MonoBehaviour;if(component && component.isActiveAndEnabled && target.ShouldShowOnScanner())info.interactables++;}
            return info;
        }
        private void UpdateFrameCapture()
        {
            try
            {
                AdvanceViewCapture();
                if(_frameCapture==null)return;
                _frameCaptureModeChanged|=FrameCaptureMode()!=_frameCaptureMode;
                if(_frameCaptureModeChanged && _viewCaptureLabel!=null)
                {RestoreViewCapture();Logger.LogWarning("[PROFILE] Paired capture aborted after a manual view change.");return;}
                if(Time.unscaledTime>=_nextCaptureLoadSample)
                {
                    int monsters=TeamComponent.GetTeamMembers(TeamIndex.Monster).Count;
                    _captureMonsterMin=Math.Min(_captureMonsterMin,monsters);_captureMonsterMax=Math.Max(_captureMonsterMax,monsters);
                    _captureMonsterSum+=monsters;_captureLoadSamples++;_nextCaptureLoadSample=Time.unscaledTime+1f;
                }
                _frameCapture.Add(Time.unscaledDeltaTime*1000f);
                if(!_frameCapture.Complete)return;
                var report=_frameCapture.Finish();_frameCapture=null;
                report.label=_frameCaptureLabel;report.version=PluginVersion;report.mode=_frameCaptureMode;report.modeChanged=_frameCaptureModeChanged;
                report.loadStart=_captureLoadStart;report.loadEnd=CaptureLoad();
                report.minimumMonsters=_captureLoadSamples==0?0:_captureMonsterMin;report.maximumMonsters=_captureMonsterMax;
                report.averageMonsters=_captureLoadSamples==0?0:(float)_captureMonsterSum/_captureLoadSamples;
                report.mapCpuSamples=_captureMapCpuSamples;report.meanMapCpuMs=(float)(_captureMapCpuTotal/report.count);report.maxMapCallbackCpuMs=_captureMapCpuMax;
                string file=System.IO.Path.Combine(BepInEx.Paths.BepInExRootPath,"SecondChance-frames-"+report.label+".json");
                File.WriteAllText(file,JsonUtility.ToJson(report,true));
                Logger.LogInfo("[PROFILE] "+report.label+" "+report.mode+": mean "+report.meanMs.ToString("F2")+"ms, p95 "+report.p95Ms.ToString("F2")+"ms, p99 "+report.p99Ms.ToString("F2")+"ms; mode changed="+report.modeChanged+". "+file);
                PrepareNextViewCapture();
            }
            catch(Exception ex){_frameCapture=null;try{if(_viewCaptureLabel!=null)RestoreViewCapture();}catch(Exception restore){Logger.LogWarning("[PROFILE] Restore failed: "+restore.Message);}Logger.LogWarning("[PROFILE] Capture stopped: "+ex.Message);}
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
            if(_instance._viewCaptureLabel!=null)return;
            _instance.BeginFrameCapture(label);
            Debug.Log("[PROFILE] Capture started. Close console and leave game foreground; avoid screenshots until completion.");
        }
        [ConCommand(commandName="sc_profile_views",flags=ConVarFlags.SenderMustBeServer,
            helpText="Debug: quiet off/compact/expanded captures with12s settling each; restores view. Usage: sc_profile_views label (or cancel). No screenshots during ~105s capture.")]
        private static void CCProfileViews(ConCommandArgs args)
        {
            var self=_instance;if(self==null || args.Count!=1)return;
            string label=args[0];
            if(label=="cancel"){if(self._viewCaptureLabel!=null)self.RestoreViewCapture();return;}
            if(!Run.instance || Run.instance.participatingPlayerCount!=1 || !Stage.instance || self._minimapDisabledAfterError || self._frameCapture!=null || self._viewCaptureLabel!=null)return;
            if(label.Length==0 || label.Length>36)return;
            foreach(char c in label)if(!char.IsLetterOrDigit(c)&&c!='_'&&c!='-')return;
            self._viewCaptureLabel=label;self._viewCaptureStep=0;self._viewCaptureStage=Stage.instance;
            self._viewCaptureEnabled=self._minimapEnabled.Value;self._viewCaptureExpanded=self._minimapExpanded;
            self.PrepareNextViewCapture();Debug.Log("[PROFILE] Paired capture scheduled. Close console; leave game quiet for about105s. sc_profile_views cancel restores original view.");
        }
        [ConCommand(commandName="sc_load_state",flags=ConVarFlags.SenderMustBeServer,helpText="Debug: save stage, difficulty, inventory, enemy/interactable counts and map view. Usage: sc_load_state label")]
        private static void CCLoadState(ConCommandArgs args)
        {
            if(_instance==null || !Run.instance || Run.instance.participatingPlayerCount!=1 || args.Count!=1)return;
            string label=args[0];if(label.Length==0 || label.Length>48)return;
            foreach(char c in label)if(!char.IsLetterOrDigit(c)&&c!='_'&&c!='-')return;
            var info=_instance.CaptureLoad();string file=System.IO.Path.Combine(BepInEx.Paths.BepInExRootPath,"SecondChance-load-"+label+".json");
            File.WriteAllText(file,JsonUtility.ToJson(info,true));Debug.Log("[LOAD] "+info.scene+" stage"+info.stage+" items"+info.inventoryItems+" monsters"+info.monsters+" "+info.view+" → "+file);
        }
    }
}
