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
        private sealed class Marker { public Transform Target; public Image Image; }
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
        public void Update(RectTransform imageRect, Camera camera, Transform terrain,
            Func<Vector3,Vector3> scale, CharacterBody body)
        {
            if (!imageRect || !camera || !terrain || !body) return;
            if (parent != imageRect) { ClearIcons(); parent = imageRect; nextRefresh=0; }
            if (Time.time >= nextRefresh)
            {
                nextRefresh = Time.time + 0.5f;
                Vector3 p=body.footPosition; discovery.Visit(p.x,p.y,p.z);
                Refresh();
            }
            VisibleCount=0;
            Vector2 size=parent.rect.size;
            foreach (Marker marker in markers.Values)
            {
                if (!marker.Image) continue;
                if (!marker.Target) { marker.Image.gameObject.SetActive(false); continue; }
                Vector3 point=camera.WorldToViewportPoint(terrain.TransformPoint(scale(marker.Target.position)));
                // Keep a full icon inside the panel at every zoom and HUD scale.
                float mx=7f/Mathf.Max(1f,size.x), my=7f/Mathf.Max(1f,size.y);
                bool visible=point.z>0f && point.x>=mx && point.x<=1f-mx && point.y>=my && point.y<=1f-my;
                marker.Image.gameObject.SetActive(visible);
                if (!visible) continue;
                marker.Image.rectTransform.anchoredPosition = new Vector2((point.x-0.5f)*size.x,(point.y-0.5f)*size.y);
                VisibleCount++;
            }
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
                    markers.Add(id,new Marker { Target=component.transform, Image=icon });
                    icon.rectTransform.SetParent(parent,false);
                    icon.rectTransform.anchorMin=icon.rectTransform.anchorMax=new Vector2(0.5f,0.5f);
                    icon.rectTransform.sizeDelta=Vector2.one*(sprite ? 12f : 7f);
                    icon.sprite=sprite; icon.preserveAspect=true; icon.raycastTarget=false;
                    icon.color=new Color(1f,0.91f,0.65f,1f);
                    if (!sprite) icon.rectTransform.localRotation=Quaternion.Euler(0f,0f,45f);
                    Outline outline=go.AddComponent<Outline>();
                    outline.effectDistance=new Vector2(1f,-1f);
                    outline.effectColor=new Color(0.015f,0.025f,0.03f,1f);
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
