using System;
using System.Collections.Generic;
using System.Linq;

/// <summary>
/// Хранит игроков сессии и назначает переиспользуемые Player ID.
/// </summary>
/// <remarks>
/// Локальные игроки — разделённый экран, слоты, клавиатурные раскладки — живут
/// в расширении приватного слоя: там же лежит и сам <c>PlayerLocal</c>. Публичная часть
/// обращается к ним только через partial-хуки, поэтому без приватного слоя трекер
/// продолжает собираться.
/// </remarks>
public partial class PlayerTracker : EntityTrackerBase<IPlayer>
{
    #region Поля и свойства

    /// <summary>
    /// Возвращает снимок зарегистрированных живых игроков.
    /// </summary>
    public List<IPlayer> Players => elements.Where(x => !x.IsNull()).ToList();

    /// <summary>
    /// Количество зарегистрированных живых игроков.
    /// </summary>
    public int PlayersCount => elements.Count(x => !x.IsNull());

    /// <summary>
    /// Количество игроков, управляемых человеком.
    /// </summary>
    public int HumanCount => elements.Count(x => !x.IsNull() && x.PlayerType == PlayerType.Human);

    /// <summary>
    /// Количество игроков, управляемых искусственным интеллектом.
    /// </summary>
    public int AICount => elements.Count(x => !x.IsNull() && x.PlayerType == PlayerType.AI);

    /// <summary>
    /// Наибольший Player ID, выделенный обычному игроку.
    /// </summary>
    private long playerIds;

    /// <summary>
    /// Следующий индекс последовательного Player ID.
    /// </summary>
    private int nextPlayerId = 0;

    /// <summary>
    /// Освобождённые Player ID, доступные для повторного использования.
    /// </summary>
    private readonly SortedSet<long> freePlayerIds = new();

    /// <summary>
    /// Трекер сущностей, в котором регистрируются игроки и на снятие из которого подписан этот.
    /// </summary>
    private EntityTracker boundEntities;

    #endregion

    #region События

    /// <summary>
    /// Вызывается при смерти игрока и передаёт убийцу и погибшего игрока.
    /// </summary>
    public event Action<IEntity, PlayerBase> OnPlayerDead;

    #endregion

    #region Методы



    /// <summary>
    /// Уничтожает игроков и сбрасывает локальные слоты и генератор Player ID.
    /// </summary>
    public override void Clear()
    {
        foreach (var player in elements.ToList())
        {
            if (!Unregister(player) || player.IsNull())
                continue;

            player.DestroyEntity(new EntityDestroyOptions { FullDestroy = true });
        }

        ClearLocalPlayers();
        ResetIds();
    }

    public void Destroy()
    {
        Clear();
    }

    private void ResetIds()
    {
        playerIds = 0;
        nextPlayerId = 0;
        freePlayerIds.Clear();
    }

    /// <summary>
    /// ID сущности (общий глобальный ID).
    /// </summary>
    public long GetPlayerEntityId()
    {
        return playerIds++;
    }

    /// <summary>
    /// CS-style Player ID (reuse freed slots).
    /// </summary>
    public long GetPlayerId()
    {
        long id;

        if (freePlayerIds.Count > 0)
        {
            id = freePlayerIds.Min;
            freePlayerIds.Remove(id);
        }
        else
        {
            id = nextPlayerId++;
        }

        return id;
    }

    private void ReleasePlayerId(long id)
    {
        freePlayerIds.Add(id);
    }

    /// <summary>
    /// Регистрирует игрока, назначает идентификаторы и вызывает вход в игру.
    /// Локальный игрок не регистрируется, если все локальные слоты заняты.
    /// </summary>
    public override bool Register(IPlayer player)
    {
        if (player == null || player.IsNull() || elements.Contains(player))
            return false;

        bool allowed = true;
        CheckRegister(player, ref allowed);

        if (!allowed)
            return false;

        EntityTracker entityTracker = BindEntities();
        if (!entityTracker.Contains(player) && !entityTracker.Register(player))
            return false;

        var playerId = GetPlayerId();
        player.GeneratePlayerId(() => playerId);
        elements.Add(player);
        RegisterLocalPlayer(player);
        this.RunMethodHooks(PlayerJoinedStage, player);

        PRLog.WriteDebug(this, $"Игрок {player.Description?.GetName() ?? "<unnamed>"} - EntityID:{player.Id}, PlayerID:{playerId} зарегистрирован.");

        return true;
    }

    /// <summary>
    /// Стадия хука «игрок вошёл в сессию».
    /// </summary>
    /// <remarks>
    /// Вход и выход игрока — событие сессии, поэтому точка принадлежит трекеру, а не
    /// самому игроку: трекер знает, когда регистрация действительно состоялась.
    /// Шина событий игрока проектная и живёт вне ядра; подписчиков может быть сколько
    /// угодно, каждый объявляет свой метод
    /// <c>[MethodHook(PlayerJoinedStage)] void Имя(IPlayer player)</c>,
    /// порядок задаёт <c>Order</c>. Без единого хука трекер продолжает работать.
    /// </remarks>
    public const string PlayerJoinedStage = "PlayerTrackerPlayerJoined";

    /// <summary>
    /// Стадия хука «игрок вышел из сессии».
    /// </summary>
    /// <remarks>
    /// Сигнатура хука — <c>void Имя(IPlayer player)</c>. Вызывается после того, как
    /// игрок убран из реестра и его Player ID освобождён.
    /// </remarks>
    public const string PlayerLeftStage = "PlayerTrackerPlayerLeft";

    /// <summary>
    /// Проверяет, можно ли регистрировать игрока.
    /// </summary>
    /// <remarks>
    /// Приватный слой отказывает локальному игроку, когда все слоты разделённого экрана
    /// заняты. Без него ограничения нет — обычным игрокам оно и не нужно.
    /// </remarks>
    partial void CheckRegister(IPlayer player, ref bool allowed);

    /// <summary>
    /// Заводит локальный слот для игрока.
    /// </summary>
    partial void RegisterLocalPlayer(IPlayer player);

    /// <summary>
    /// Освобождает локальный слот игрока.
    /// </summary>
    partial void UnregisterLocalPlayer(IPlayer player);

    /// <summary>
    /// Сбрасывает таблицу локальных игроков.
    /// </summary>
    partial void ClearLocalPlayers();

    internal void CollectLocalViewPositions(List<UnityEngine.Vector3> positions) =>
        AppendLocalViewPositions(positions);

    partial void AppendLocalViewPositions(List<UnityEngine.Vector3> positions);

    /// <summary>
    /// Удаляет игрока и освобождает его Player ID и локальный слот.
    /// </summary>
    public override bool Unregister(IPlayer player)
    {
        if (player == null || !elements.Remove(player))
            return false;

        EntityService.Instance.Unregister(player);
        ReleasePlayerId(player.PlayerId);
        UnregisterLocalPlayer(player);
        this.RunMethodHooks(PlayerLeftStage, player);
        PRLog.WriteDebug(this,
            $"Игрок {player.Description?.GetName() ?? "<unnamed>"} - ID:{player.Id} удален из сессии.");

        return true;
    }

    /// <summary>
    /// Подписывается на снятие сущностей у текущего трекера сущностей.
    /// </summary>
    /// <remarks>
    /// Игрока могут снять с учёта сущностей напрямую, минуя этот трекер (например, общая
    /// очистка). Тогда снимаем его и здесь: владелец учёта игроков — этот трекер, и знать
    /// об игроках трекеру сущностей незачем.
    /// </remarks>
    private EntityTracker BindEntities()
    {
        EntityTracker current = EntityService.Instance;

        if (ReferenceEquals(current, boundEntities))
            return current;

        if (boundEntities != null)
            boundEntities.Unregistered -= OnEntityUnregistered;

        boundEntities = current;

        if (current != null)
            current.Unregistered += OnEntityUnregistered;

        return current;
    }

    private void OnEntityUnregistered(IEntity entity)
    {
        // Повторный вход из собственного Unregister безопасен: игрок уже удалён из elements.
        if (entity is IPlayer player)
            Unregister(player);
    }

    public void InvokeOnPlayerDead(IEntity killer, PlayerBase player)
    {
        OnPlayerDead?.Invoke(killer, player);
    }

    #endregion
}
