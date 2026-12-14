using System.Collections.Generic;
using System.Linq;
using UnityEngine;

public class HudTracker : TrackerBase<IHudElement>
{
    public const int MainLayer = 0;
    public const int CutSceneLayer = 1;

    private sealed class LayerState
    {
        public bool Enabled;
        public readonly HashSet<object> ShowSources = new();
        public readonly HashSet<object> HideSources = new();

        public bool Visible => (Enabled || ShowSources.Count != 0) && HideSources.Count == 0;
    }

    private sealed class Entry
    {
        public int Layer;
        public bool? Applied;
    }

    private readonly HashSet<object> hideSources = new();
    private readonly Dictionary<int, LayerState> layers = new();
    private readonly Dictionary<IHudElement, Entry> entries = new();
    private bool isVisibleSet = true;
    private bool isVisibleApplied = true;
    private bool applying;
    private bool pending;

    // Legacy global gate; independent layers do not change this value.
    public bool IsVisible => isVisibleSet && hideSources.Count == 0;

    public bool IsLayerVisible(int layer) =>
        IsVisible && (layers.TryGetValue(layer, out LayerState state) ? state.Visible : layer == MainLayer);

    public override bool Register(IHudElement element) => Register(element, MainLayer);

    public bool Register(IHudElement element, int layer)
    {
        RemoveDestroyedElements();
        if (IsDead(element) || entries.ContainsKey(element))
            return false;

        elements.Add(element);
        entries.Add(element, new Entry { Layer = layer });
        Apply();
        return true;
    }

    public override bool Unregister(IHudElement element)
    {
        RemoveDestroyedElements();
        if (IsDead(element) || !entries.Remove(element))
            return false;
        return elements.Remove(element);
    }

    public bool SetElementLayer(IHudElement element, int layer)
    {
        if (IsDead(element) || !entries.TryGetValue(element, out Entry entry) || entry.Layer == layer)
            return false;

        entry.Layer = layer;
        Apply();
        return true;
    }

    public void SetVisible(bool isVisible)
    {
        isVisibleSet = isVisible;
        Apply();
    }

    public void Hide(object source)
    {
        if (!IsDead(source) && hideSources.Add(source))
            Apply();
    }

    public void Release(object source)
    {
        if (source != null && hideSources.Remove(source))
            Apply();
    }

    public bool IsHiddenBy(object source) => !IsDead(source) && hideSources.Contains(source);

    public void ReleaseAll()
    {
        if (hideSources.Count == 0)
            return;

        hideSources.Clear();
        Apply();
    }

    public void SetLayerVisible(int layer, bool visible)
    {
        GetLayer(layer).Enabled = visible;
        Apply();
    }

    public void ShowLayer(int layer, object source)
    {
        if (!IsDead(source) && GetLayer(layer).ShowSources.Add(source))
            Apply();
    }

    public void HideLayer(int layer, object source)
    {
        if (!IsDead(source) && GetLayer(layer).HideSources.Add(source))
            Apply();
    }

    public void ReleaseLayer(int layer, object source)
    {
        if (source == null || !layers.TryGetValue(layer, out LayerState state))
            return;

        bool changed = state.ShowSources.Remove(source);
        changed |= state.HideSources.Remove(source);
        if (changed)
            Apply();
    }

    private LayerState GetLayer(int layer)
    {
        if (!layers.TryGetValue(layer, out LayerState state))
            layers.Add(layer, state = new LayerState { Enabled = layer == MainLayer });

        return state;
    }

    private static bool IsDead(object source) => source == null || source is Object unityObject && unityObject == null;

    private void Apply()
    {
        pending = true;
        if (applying)
            return;

        applying = true;
        try
        {
            while (pending)
            {
                pending = false;
                hideSources.RemoveWhere(IsDead);
                foreach (LayerState state in layers.Values)
                {
                    state.ShowSources.RemoveWhere(IsDead);
                    state.HideSources.RemoveWhere(IsDead);
                }

                RemoveDestroyedElements();
                foreach (IHudElement element in elements.ToArray())
                {
                    if (IsDead(element) || !entries.TryGetValue(element, out Entry entry))
                        continue;

                    bool visible = IsLayerVisible(entry.Layer);
                    if (entry.Applied == visible)
                        continue;

                    entry.Applied = visible;
                    element.SetHudVisible(visible);
                }

                // Reentrant callbacks can change layers or registrations. Settle them before a global notification.
                if (pending)
                    continue;

                bool global = IsVisible;
                if (isVisibleApplied != global)
                {
                    isVisibleApplied = global;
                    HudVisibilityEvents.RaiseVisibilityChanged(global);
                }
            }
        }
        finally
        {
            applying = false;
        }
    }

    public IEnumerable<T> GetElements<T>() where T : class, IHudElement
    {
        RemoveDestroyedElements();
        return elements.OfType<T>();
    }

    private void RemoveDestroyedElements()
    {
        for (int i = elements.Count - 1; i >= 0; i--)
        {
            IHudElement element = elements[i];
            if (!IsDead(element))
                continue;
            if (element != null)
                entries.Remove(element);
            elements.RemoveAt(i);
        }
    }
}
