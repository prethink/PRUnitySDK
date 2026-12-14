using UnityEngine;
using UnityEngine.UI;

[RequireComponent(typeof(Canvas))]
public class HudCanvasElement : MonoBehaviour, IHudElement
{
    [SerializeField] private int hudLayer = HudTracker.MainLayer;
    private Canvas canvas;
    private GraphicRaycaster raycaster;
    private bool enableRaycasterOnShow;

    public int HudLayer => hudLayer;

    public void SetLayer(int layer)
    {
        if (hudLayer == layer)
            return;
        hudLayer = layer;
        if (canvas != null)
            PRUnitySDK.Trackers.Hud.SetElementLayer(this, layer);
    }

    public void SetHudVisible(bool isVisible)
    {
        if (canvas == null)
            canvas = GetComponent<Canvas>();

        if (canvas != null)
            canvas.enabled = isVisible;

        // A disabled Canvas must not keep accepting clicks through its raycaster.
        if (raycaster == null)
            return;
        if (!isVisible && raycaster.enabled)
        {
            enableRaycasterOnShow = true;
            raycaster.enabled = false;
        }
        else if (isVisible && enableRaycasterOnShow)
        {
            raycaster.enabled = true;
            enableRaycasterOnShow = false;
        }
    }

    private void Awake()
    {
        canvas = GetComponent<Canvas>();
        raycaster = GetComponent<GraphicRaycaster>();
        PRUnitySDK.Trackers.Hud.Register(this, hudLayer);
    }

    private void OnDestroy()
    {
        PRUnitySDK.Trackers.Hud.Unregister(this);
    }
}
