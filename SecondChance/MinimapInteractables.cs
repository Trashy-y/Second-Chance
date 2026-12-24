using System;
using System.Collections.Generic;
using RoR2;
using RoR2.UI;
using UnityEngine;
using UnityEngine.UI;

namespace SecondChance
{
    // UI icons are owned by this panel, independent of F5 and Radar Scanner.
    internal sealed class MinimapInteractables
    {
        private sealed class Marker { public Transform Target; public Vector3 LocalAnchor; public string AnchorKind; public Image Image; public MinimapElevationBadge HeightBadge; public float RelativeHeight; public int HeightRelation; public readonly RadarIconEcho Echo=new RadarIconEcho(); public double RingedPing=double.NegativeInfinity; }
        [Serializable]
        internal sealed class MarkerSnapshot
        {
            public string name,anchorKind;
            public Vector3 objectOrigin,worldAnchor;
            public Vector2 panelPosition,expectedPanelPosition;
            public bool visible;
            public float errorPixels;
            public float relativeHeight;
            public int heightRelation;
        }
        public bool Block; // the floating model has corners, the round map has not
        public float MaximumProjectionErrorPixels { get; private set; }
        private readonly MapDiscovery discovery = new MapDiscovery();
        private readonly Dictionary<int, Marker> markers = new Dictionary<int, Marker>();
        private readonly HashSet<int> live = new HashSet<int>();
        private readonly List<int> removed = new List<int>();
        private RectTransform parent;
        private float nextRefresh;
        public int KnownCount => markers.Count;
        public int VisibleCount { get; private set; }
        public int DiscoveredCells => discovery.Count;
        public void Clear()
        {
            ClearIcons(); discovery.Clear(); nextRefresh = 0;
        }
        private void ClearIcons()
        {
            foreach (Marker marker in markers.Values)
                if (marker.Image) UnityEngine.Object.Destroy(marker.Image.gameObject);
            markers.Clear(); VisibleCount=0;
        }
        public void Update(RawImage rawImage, Camera camera, Transform terrain,
            Func<Vector3,Vector3> scale, CharacterBody body, float revealRadius,Func<Vector3,bool> terrainKnown=null,bool sweepIcons=false,MinimapRadarPulse pulse=null)
        {
            if (!rawImage || !camera || !terrain || !body) return;
            RectTransform imageRect=rawImage.rectTransform;
            if (parent != imageRect) { ClearIcons(); parent = imageRect; nextRefresh=0; }
            if (Time.time >= nextRefresh)
            {
                nextRefresh = Time.time + 0.2f;
                Vector3 p=body.footPosition; discovery.Visit(p.x,p.y,p.z,revealRadius);
                Refresh();
            }
            VisibleCount=0;
            Vector2 size=parent.rect.size;
            Rect uv=rawImage.uvRect;
            foreach (Marker marker in markers.Values)
            {
                if (!marker.Image) continue;
                if (!marker.Target) { marker.Image.gameObject.SetActive(false); continue; }
                Vector3 anchor=marker.Target.TransformPoint(marker.LocalAnchor);
                Vector3 point=camera.WorldToViewportPoint(terrain.TransformPoint(scale(anchor)));
                float x,y;
                bool visible=MapProjection.TryPanel(point.x,point.y,point.z,uv.x,uv.y,uv.width,uv.height,
                    size.x,size.y,7f,out x,out y);
                float alpha=sweepIcons ? (visible?marker.Echo.Sample(x,y,Time.unscaledTime):0f) : 1f;
                // Hide edge icons instead of moving their true world anchors.
                float radius=Mathf.Min(size.x,size.y)*0.5f-8f;
                visible &= alpha>0.01f && (Block || x*x+y*y<=radius*radius);
                if(terrainKnown!=null)visible &= terrainKnown(anchor);
                marker.RelativeHeight=anchor.y-body.footPosition.y;
                marker.HeightRelation=MapPresentation.RelativeHeight(marker.RelativeHeight);
                var heightTint=MapElevation.Tint(MapElevation.HeightPosition(marker.RelativeHeight),true);
                Color tint=new Color(heightTint.R,heightTint.G,heightTint.B,alpha);
                marker.Image.color=tint;
                if(marker.HeightBadge){marker.HeightBadge.SetDirection(marker.HeightRelation);marker.HeightBadge.color=tint;marker.HeightBadge.gameObject.SetActive(visible && marker.HeightRelation!=0);}
                marker.Image.gameObject.SetActive(visible);
                if (!visible) continue;
                marker.Image.rectTransform.anchoredPosition=new Vector2(x,y);
                // Radar return: a ring on the beam's first pass and a brief pop of the icon.
                float pop=1f;
                if(sweepIcons)
                {
                    double ping=marker.Echo.LastPing;
                    float since=(float)(Time.unscaledTime-ping);
                    // Only ring fresh returns; an icon that scrolls into range mid-fade stays quiet.
                    if(ping!=marker.RingedPing){marker.RingedPing=ping;if(pulse&&since<0.25f)pulse.Ping(new Vector2(x,y));}
                    if(since>=0f&&since<0.3f)pop=1f+0.4f*(1f-since/0.3f);
                }
                marker.Image.rectTransform.localScale=new Vector3(pop,pop,1f);
                VisibleCount++;
            }
        }
        internal static Vector3 Footprint(MonoBehaviour component,out string kind)
        {
            Vector3 root=component.transform.position;
            Bounds bounds=new Bounds();bool found=false;
            foreach(Collider collider in component.GetComponentsInChildren<Collider>())
            {
                if(!collider || !collider.enabled || collider.isTrigger) continue;
                Bounds next=collider.bounds;
                // Exclude large effect/zone colliders rather than anchoring a chest to its aura.
                if(next.size.x>16f || next.size.y>16f || next.size.z>16f ||
                    (next.center-root).sqrMagnitude>256f) continue;
                if(!found) {bounds=next;found=true;} else bounds.Encapsulate(next);
            }
            Vector3 anchor=found?new Vector3(bounds.center.x,bounds.min.y,bounds.center.z):root;
            kind=found?"collider footprint":"interaction transform";
            RaycastHit support;
            if(Physics.Raycast(anchor+Vector3.up*0.5f,Vector3.down,out support,3f,
                LayerMask.GetMask("World"),QueryTriggerInteraction.Ignore) && support.normal.y>0.4f &&
                Mathf.Abs(support.point.y-anchor.y)<=2.5f)
            {anchor.y=support.point.y;kind+=" on nearby support";}
            return anchor;
        }
        public MarkerSnapshot[] Diagnostics(RawImage image,Camera camera,Transform terrain,Func<Vector3,Vector3> scale)
        {
            var result=new List<MarkerSnapshot>();MaximumProjectionErrorPixels=0;
            if(!image || !camera || !terrain) return result.ToArray();
            Canvas canvas=image.canvas;
            Camera uiCamera=canvas && canvas.renderMode!=RenderMode.ScreenSpaceOverlay?canvas.rootCanvas.worldCamera:null;
            Rect rect=image.rectTransform.rect,uv=image.uvRect;
            Matrix4x4 projection=camera.projectionMatrix*camera.worldToCameraMatrix;
            foreach(var marker in markers.Values)
            {
                if(!marker.Target || !marker.Image) continue;
                Vector3 anchor=marker.Target.TransformPoint(marker.LocalAnchor);
                Vector3 world=terrain.TransformPoint(scale(anchor));
                // Independent matrix projection verifies the viewport-based runtime path.
                Vector4 clip=projection*new Vector4(world.x,world.y,world.z,1f);
                float u=(clip.x/clip.w*0.5f+0.5f-uv.x)/uv.width;
                float v=(clip.y/clip.w*0.5f+0.5f-uv.y)/uv.height;
                Vector2 expected=new Vector2((u-0.5f)*rect.width,(v-0.5f)*rect.height);
                Vector3 expectedWorld=image.rectTransform.TransformPoint(new Vector3(expected.x+rect.center.x,expected.y+rect.center.y,0));
                float error=Vector2.Distance(RectTransformUtility.WorldToScreenPoint(uiCamera,expectedWorld),
                    RectTransformUtility.WorldToScreenPoint(uiCamera,marker.Image.rectTransform.position));
                bool visible=marker.Image.gameObject.activeInHierarchy;
                if(visible) MaximumProjectionErrorPixels=Mathf.Max(MaximumProjectionErrorPixels,error);
                result.Add(new MarkerSnapshot {name=marker.Target.name,anchorKind=marker.AnchorKind,
                    objectOrigin=marker.Target.position,worldAnchor=anchor,panelPosition=marker.Image.rectTransform.anchoredPosition,
                    expectedPanelPosition=expected,visible=visible,errorPixels=visible?error:0,relativeHeight=marker.RelativeHeight,heightRelation=marker.HeightRelation});
            }
            return result.ToArray();
        }
        private void Refresh()
        {
            live.Clear();
            List<IInteractable> instances=InterfaceInstanceTracker<IInteractable>.GetInstancesList();
            if (instances != null)
                foreach (IInteractable interactable in instances)
                {
                    MonoBehaviour component=interactable as MonoBehaviour;
                    if (!component || !component.isActiveAndEnabled || !interactable.ShouldShowOnScanner()) continue;
                    Vector3 p=component.transform.position;
                    if (!discovery.Contains(p.x,p.y,p.z)) continue;
                    int id=component.gameObject.GetInstanceID();
                    if (!live.Add(id) || markers.ContainsKey(id)) continue;
                    Sprite sprite=PingIndicator.GetInteractableIcon(component.gameObject);
                    GameObject go=new GameObject("SecondChanceMapInteractable",typeof(RectTransform),typeof(Image));
                    Image icon=go.GetComponent<Image>();
                    // Own partial creation before any optional setup can fail.
                    string anchorKind;
                    Vector3 anchor=Footprint(component,out anchorKind);
                    markers.Add(id,new Marker { Target=component.transform,
                        LocalAnchor=component.transform.InverseTransformPoint(anchor),AnchorKind=anchorKind,Image=icon });
                    icon.rectTransform.SetParent(parent,false);
                    icon.rectTransform.anchorMin=icon.rectTransform.anchorMax=new Vector2(0.5f,0.5f);
                    icon.rectTransform.pivot=new Vector2(0.5f,0.5f);
                    icon.rectTransform.sizeDelta=Vector2.one*(sprite ? 12f : 7f);
                    icon.sprite=sprite; icon.preserveAspect=true; icon.raycastTarget=false;
                    icon.color=new Color(1f,0.91f,0.65f,1f);
                    if (!sprite) icon.rectTransform.localRotation=Quaternion.Euler(0f,0f,45f);
                    Outline outline=go.AddComponent<Outline>();
                    outline.effectDistance=new Vector2(1f,-1f);
                    outline.effectColor=new Color(0.015f,0.025f,0.03f,1f);
                    var badge=new GameObject("SecondChanceInteractableHeight",typeof(RectTransform),typeof(MinimapElevationBadge));
                    var badgeRect=badge.GetComponent<RectTransform>();badgeRect.SetParent(icon.rectTransform,false);
                    badgeRect.anchorMin=badgeRect.anchorMax=new Vector2(0.5f,0.5f);
                    Quaternion counterRotation=Quaternion.Inverse(icon.rectTransform.localRotation);Vector3 offset=counterRotation*new Vector3(8,0,0);
                    badgeRect.localRotation=counterRotation;badgeRect.anchoredPosition=new Vector2(offset.x,offset.y);badgeRect.sizeDelta=new Vector2(10,10);
                    markers[id].HeightBadge=badge.GetComponent<MinimapElevationBadge>();markers[id].HeightBadge.raycastTarget=false;
                }
            removed.Clear();
            foreach (KeyValuePair<int,Marker> pair in markers)
                if (!live.Contains(pair.Key) || !pair.Value.Target || !pair.Value.Image) removed.Add(pair.Key);
            foreach (int id in removed)
            {
                if (markers[id].Image) UnityEngine.Object.Destroy(markers[id].Image.gameObject);
                markers.Remove(id);
            }
        }
    }
}
