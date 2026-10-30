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
            if(_frameCapture==null)return;
            try
            {
                _frameCaptureModeChanged|=FrameCaptureMode()!=_frameCaptureMode;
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
            _instance._captureLoadStart=_instance.CaptureLoad();_instance._nextCaptureLoadSample=0;
            _instance._captureMonsterMin=int.MaxValue;_instance._captureMonsterMax=0;_instance._captureMonsterSum=0;_instance._captureLoadSamples=0;
            _instance._frameCapture=new FrameTimingCapture();
            Debug.Log("[PROFILE] Capture started. Close console and leave game foreground; avoid screenshots until completion.");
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
