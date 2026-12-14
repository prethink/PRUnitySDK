/// <summary>
/// Видимость постоянного интерфейса.
/// </summary>
/// <remarks>
/// Короткие обёртки над <see cref="HudTracker"/>: состояние и список элементов держит он,
/// а обращаются к интерфейсу обычно отсюда — рядом с окнами, поверх которых он и лежит.
/// </remarks>
public partial class PRWindowsContainer
{
    /// <summary>
    /// Постоянный интерфейс показан.
    /// </summary>
    private readonly System.Collections.Generic.Dictionary<(int Layer, int SortingOrder), PRContainer> hudLayerCanvases = new();

    public bool IsHudVisible => PRUnitySDK.Trackers.Hud.IsVisible;

    /// <summary>
    /// Returns the shared Main HUD or a separate canvas for the requested layer.
    /// Sorting order controls rendering independently of the layer ID.
    /// </summary>
    public PRContainer GetHudCanvas(int layer, int sortingOrder = HudSortingOrder + 1)
    {
        if (layer == HudTracker.MainLayer)
            return HudCanvas;

        var key = (layer, sortingOrder);
        if (!hudLayerCanvases.TryGetValue(key, out PRContainer canvas) || canvas == null)
        {
            canvas = CreateScreenCanvas($"Windows.HudCanvas.{layer}.{sortingOrder}", sortingOrder);
            canvas.gameObject.AddComponent<HudCanvasElement>().SetLayer(layer);
            hudLayerCanvases[key] = canvas;
        }
        return canvas;
    }

    /// <summary>
    /// Показывает постоянный интерфейс.
    /// </summary>
    public void ShowHud() => SetHudVisible(true);

    /// <summary>
    /// Прячет постоянный интерфейс: полосы, панель быстрого доступа и подобное.
    /// </summary>
    /// <remarks>
    /// Окна не задевает: их canvas отдельный и лежит выше.
    /// </remarks>
    public void HideHud() => SetHudVisible(false);

    /// <summary>
    /// Задаёт видимость постоянного интерфейса.
    /// </summary>
    /// <param name="isVisible">Показать интерфейс.</param>
    public void SetHudVisible(bool isVisible) => PRUnitySDK.Trackers.Hud.SetVisible(isVisible);
}
