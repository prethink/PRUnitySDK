#if PRSDK_TESTS
using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

public class EntityTrackerSearchTests
{
    private EntityTracker entities;
    private PlayerTracker players;
    private EntityTracker previousEntities;
    private PlayerTracker previousPlayers;
    private IServerTime previousServerTime;
    private readonly List<EntityMetadata> metadataAssets = new();
    private readonly List<GameObject> gameObjects = new();

    [SetUp]
    public void SetUp()
    {
        previousEntities = EntityService.Instance;
        previousPlayers = PlayerService.Instance;
        // События урона и смерти берут время у SDK, а в EditMode он не запущен.
        previousServerTime = PRUnitySDK.ServerTime;
        PRUnitySDK.ServerTime ??= new LocalServerTime();
        entities = new EntityTracker();
        players = new PlayerTracker();
        EntityService.Override(entities);
        PlayerService.Override(players);
    }

    [TearDown]
    public void TearDown()
    {
        foreach (var gameObject in gameObjects)
            UnityEngine.Object.DestroyImmediate(gameObject);
        gameObjects.Clear();
        EntityService.Override(previousEntities);
        PlayerService.Override(previousPlayers);
        PRUnitySDK.ServerTime = previousServerTime;
        foreach (var metadata in metadataAssets)
            UnityEngine.Object.DestroyImmediate(metadata);
        metadataAssets.Clear();
    }

    [Test]
    public void DefaultSearch_IncludesHiddenAndPooledEntities()
    {
        // Arrange
        var visible = Add(new TestEntity());
        var hidden = Add(new TestEntity { OnScene = false });
        var pooled = Add(new TestEntity { OnScene = false, InPool = true });

        // Act
        var actual = entities.GetEntities();

        // Assert
        CollectionAssert.AreEqual(new[] { visible, hidden, pooled }, actual);

        // Act
        entities.GetEntities().Clear();

        // Assert
        Assert.AreEqual(3, entities.GetEntitiesCount());
    }

    [TestCase(EntitySearchFlags.None, 4)]
    [TestCase(EntitySearchFlags.OnScene, 3)]
    [TestCase(EntitySearchFlags.InPool, 1)]
    [TestCase(EntitySearchFlags.NotInPool, 3)]
    [TestCase(EntitySearchFlags.Visible, 2)]
    [TestCase(EntitySearchFlags.Hidden, 0)]
    [TestCase(EntitySearchFlags.NotVisible, 2)]
    [TestCase(EntitySearchFlags.Alive, 2)]
    [TestCase(EntitySearchFlags.Dead, 1)]
    [TestCase(EntitySearchFlags.Visible | EntitySearchFlags.Alive, 1)]
    [TestCase(EntitySearchFlags.Visible | EntitySearchFlags.Hidden, 0)]
    [TestCase(EntitySearchFlags.Alive | EntitySearchFlags.Dead, 0)]
    [TestCase(EntitySearchFlags.InPool | EntitySearchFlags.NotInPool, 0)]
    public void Flags_FilterStateAndCountsAgree(EntitySearchFlags flags, int expected)
    {
        // Arrange
        Add(NewHealthEntity(true));
        Add(NewHealthEntity(false));
        Add(NewHealthEntity(true, inPool: true));
        Add(new TestEntity { OnScene = false });

        // Act
        var actual = entities.GetEntities(flags).Count;

        // Assert
        Assert.AreEqual(expected, actual);
        Assert.AreEqual(expected, entities.GetEntitiesCount(flags));
    }

    [Test]
    public void StateChanges_AreReadAtSearchTime()
    {
        // Arrange
        var entity = Add(NewHealthEntity(true));

        // Act
        var actual = entities.GetEntitiesCount(EntitySearchFlags.Visible | EntitySearchFlags.Alive);

        // Assert
        Assert.AreEqual(1, actual);

        // Act
        entity.Alive = false;

        // Assert
        Assert.AreEqual(0, entities.GetEntitiesCount(EntitySearchFlags.Alive));
        Assert.AreEqual(1, entities.GetEntitiesCount(EntitySearchFlags.Dead));

        // Act
        entity.InPool = true;

        // Assert
        Assert.AreEqual(0, entities.GetEntitiesCount(EntitySearchFlags.Visible));
    }

    [Test]
    public void HealthFilter_RequiresProviderWithExistingHealth()
    {
        // Arrange
        var gameObject = new GameObject("EntityTracker unprovided health test");
        gameObjects.Add(gameObject);
        var entity = gameObject.AddComponent<Entity>();
        gameObject.AddComponent<HealthComponent>().InitHealth();

        // Act
        var actual = entities.Register(entity);

        // Assert
        Assert.IsTrue(actual);

        // Act
        Add(new TestHealthEntity());

        // Assert
        Assert.IsEmpty(entities.GetEntities(EntitySearchFlags.Alive));
        Assert.IsEmpty(entities.GetEntities(EntitySearchFlags.Dead));

        // Act
        var provider = Add(NewHealthEntity(true));
        UnityEngine.Object.DestroyImmediate(provider.Health);

        // Assert
        Assert.IsEmpty(entities.GetEntities(EntitySearchFlags.Alive));
        Assert.IsEmpty(entities.GetEntities(EntitySearchFlags.Dead));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void PlayerInitialization_ProvidesOneProtectedHealthComponent(bool healthAlreadyExists)
    {
        // Arrange
        var gameObject = new GameObject("EntityTracker protected player test");
        gameObjects.Add(gameObject);
        var player = gameObject.AddComponent<EntityTrackerPlayerSearchTestEntity>();
        var existing = healthAlreadyExists ? gameObject.AddComponent<HealthComponent>() : null;
        player.InitializeForTest(NewMetadata());

        // Act
        IHealthProvider provider = player;

        // Assert
        Assert.IsNotNull(provider.Health);
        if (existing != null)
            Assert.AreSame(existing, provider.Health);

        // Assert
        Assert.AreEqual(1, gameObject.GetComponents<HealthComponent>().Length);
        Assert.IsTrue(provider.Health.IsImmortal);
        Assert.IsTrue(provider.Health.IsBlockDamage);
        Assert.IsTrue(provider.Health.IsAlive());

        // Act
        var actual = entities.Register(player);

        // Assert
        Assert.IsTrue(actual);
        CollectionAssert.AreEqual(new[] { player }, entities.GetEntities(EntitySearchFlags.Visible | EntitySearchFlags.Alive));
    }

    [Test]
    public void ImmortalPlayer_RequiresForceToKillAndCanRevive()
    {
        // Arrange
        var gameObject = new GameObject("EntityTracker forced player death test");
        gameObjects.Add(gameObject);
        var player = gameObject.AddComponent<EntityTrackerPlayerSearchTestEntity>();
        player.InitializeForTest(NewMetadata());
        entities.Register(player);
        var health = player.Health;
        int deaths = 0;
        int healthChanges = 0;
        health.OnEntityDead += (_, _) => deaths++;
        health.OnHealthChange += _ => healthChanges++;

        // Act
        DamageOutcome blocked = health.Kill(player);

        // Assert
        Assert.AreEqual(DamageResult.Blocked, blocked.Result);
        Assert.IsFalse(blocked.WasApplied);
        Assert.AreEqual(health.MaxHealth, health.Health);
        Assert.IsTrue(health.IsAlive());
        Assert.AreEqual(0, deaths);
        Assert.AreEqual(0, healthChanges);
        Assert.IsNull(health.Killer);

        // Act
        DamageOutcome killed = health.Kill(player, force: true);

        // Assert
        Assert.AreEqual(DamageResult.Killed, killed.Result);
        Assert.IsFalse(health.IsAlive());
        Assert.AreEqual(0, health.Health);
        Assert.AreSame(player, health.Killer);
        Assert.AreEqual(1, deaths);
        Assert.AreEqual(1, healthChanges);
        Assert.AreEqual(1, entities.GetEntitiesCount(EntitySearchFlags.Dead));
        Assert.AreEqual(DamageResult.NotHandled, health.Kill(player, force: true).Result);
        Assert.AreEqual(1, deaths);

        // Act
        health.Revive(null, health.MaxHealth, Vector3.zero, Quaternion.identity);

        // Assert
        Assert.IsTrue(health.IsAlive());
        Assert.IsNull(health.Killer);
        Assert.IsTrue(health.IsImmortal);
        Assert.IsTrue(health.IsBlockDamage);
        Assert.AreEqual(1, entities.GetEntitiesCount(EntitySearchFlags.Alive));
        Assert.AreEqual(0, entities.GetEntitiesCount(EntitySearchFlags.Dead));
    }

    [Test]
    public void Kill_RespectsImmortalityWithoutSourceAndIgnoresAttackBlock()
    {
        // Arrange
        var entity = NewHealthEntity(true);
        var health = entity.Health;
        health.SetOverrideIsAlive(null);
        health.InitHealth();

        // Act
        health.SetBlockDamage(true).SetImmortal(true);

        // Assert
        Assert.AreEqual(DamageResult.Blocked, health.KillByGame().Result);
        Assert.AreEqual(DamageResult.Killed, health.KillByGame(force: true).Result);

        // Act
        health.InitHealth();
        health.SetImmortal(false);

        // Assert
        Assert.AreEqual(DamageResult.Killed, health.Kill(null).Result);
    }

    [Test]
    public void Metadata_MatchesBaseAndOverrideByReference()
    {
        // Arrange
        var first = NewMetadata();
        var second = NewMetadata();
        var unrelated = NewMetadata();
        var entity = Add(new TestEntity { Description = new EntityDescription(first, second) });

        // Act
        var actual = entities.GetEntities(first);

        // Assert
        CollectionAssert.AreEqual(new[] { entity }, actual);
        CollectionAssert.AreEqual(new[] { entity }, entities.GetEntities(second));
        Assert.IsEmpty(entities.GetEntities(unrelated));
        Assert.AreEqual(1, entities.GetEntitiesCount(first));
    }

    [Test]
    public void HideFilter_FollowsDestroyAndRestoration()
    {
        // Arrange
        var gameObject = new GameObject("EntityTracker hide test");
        var entity = gameObject.AddComponent<Entity>();
        try
        {
            // Arrange
            var dispose = new EnumerationReference<EntityDisposeEnumerations>();
            dispose.Set(EntityDisposeEnumerations.Hide);
            typeof(EntityBase).GetField("EntityDisposeAction",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                .SetValue(entity, dispose);
            entities.Register(entity);

            // Act
            var actual = entities.GetEntitiesCount(EntitySearchFlags.Hidden);

            // Assert
            Assert.AreEqual(0, actual);

            // Act
            entity.DestroyEntity();

            // Assert
            Assert.AreEqual(1, entities.GetEntitiesCount(EntitySearchFlags.Hide));
            Assert.AreEqual(1, entities.GetEntitiesCount(EntitySearchFlags.Hidden));
            Assert.AreEqual(1, entities.GetEntitiesCount(EntitySearchFlags.Hide | EntitySearchFlags.HideWire));
            Assert.AreEqual(0, entities.GetEntitiesCount(EntitySearchFlags.HideWire | EntitySearchFlags.HideWirePolygons));

            // Act
            entity.RestoreHideEvent(null);

            // Assert
            Assert.AreEqual(1, entities.GetEntitiesCount(EntitySearchFlags.Visible));
            Assert.AreEqual(0, entities.GetEntitiesCount(EntitySearchFlags.Hidden));
        }
        finally
        {
            entities.Unregister(entity);
            UnityEngine.Object.DestroyImmediate(gameObject);
        }
    }

    [TestCase(EntitySearchFlags.Hide)]
    [TestCase(EntitySearchFlags.HideWire)]
    [TestCase(EntitySearchFlags.HideWirePolygons)]
    public void HideFilter_UsesCurrentDisposeActionAndActivity(EntitySearchFlags flag)
    {
        // Arrange
        var gameObject = new GameObject("EntityTracker dispose filter test");
        var entity = gameObject.AddComponent<Entity>();
        try
        {
            // Arrange
            var dispose = new EnumerationReference<EntityDisposeEnumerations>();
            dispose.Set(flag == EntitySearchFlags.Hide ? EntityDisposeEnumerations.Hide
                : flag == EntitySearchFlags.HideWire ? EntityDisposeEnumerations.HideWire
                : EntityDisposeEnumerations.HideWirePolygons);
            typeof(EntityBase).GetField("EntityDisposeAction",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                .SetValue(entity, dispose);
            entities.Register(entity);

            // Act
            var actual = entities.GetEntities(EntitySearchFlags.Hidden);

            // Assert
            Assert.IsEmpty(actual);

            // Act
            gameObject.SetActive(false);

            // Assert
            CollectionAssert.AreEqual(new[] { entity }, entities.GetEntities(flag));
            Assert.AreEqual(1, entities.GetEntitiesCount(EntitySearchFlags.Hidden));
            Assert.AreEqual(0, entities.GetEntitiesCount(EntitySearchFlags.Hidden & ~flag));
            Assert.AreEqual(1, entities.GetEntitiesCount(flag | EntitySearchFlags.Hide));
            Assert.AreEqual(0, entities.GetEntitiesCount(flag | EntitySearchFlags.Visible));

            // Act
            dispose.Set(EntityDisposeEnumerations.Destroy);

            // Assert
            Assert.IsEmpty(entities.GetEntities(EntitySearchFlags.Hidden));
            CollectionAssert.AreEqual(new[] { entity }, entities.GetEntities(EntitySearchFlags.NotVisible));
        }
        finally
        {
            entities.Unregister(entity);
            UnityEngine.Object.DestroyImmediate(gameObject);
        }
    }

    [Test]
    public void DefinitionAndConfiguredMetadata_BothFindTheEntity()
    {
        // Arrange
        var metadata = NewMetadata();
        var firstDefinition = NewMetadata();
        var secondDefinition = NewMetadata();
        var firstObject = new GameObject("First definition entity");
        var secondObject = new GameObject("Second definition entity");
        var first = firstObject.AddComponent<EntityDefinitionSearchTestEntity>();
        var second = secondObject.AddComponent<EntityDefinitionSearchTestEntity>();
        try
        {
            // Arrange
            first.ConfigureForTest(metadata, firstDefinition);
            second.ConfigureForTest(metadata, secondDefinition);
            entities.Register(first);
            entities.Register(second);

            // Act
            var actual = entities.GetEntities(firstDefinition);

            // Assert
            CollectionAssert.AreEqual(new[] { first }, actual);
            CollectionAssert.AreEqual(new[] { second }, entities.GetEntities(secondDefinition));
            CollectionAssert.AreEqual(new[] { first, second }, entities.GetEntities(metadata));
            Assert.AreEqual(1, entities.GetEntitiesCount(firstDefinition, EntitySearchFlags.Visible));

            // Act
            firstObject.SetActive(false);

            // Assert
            Assert.AreEqual(0, entities.GetEntitiesCount(firstDefinition, EntitySearchFlags.Visible));
            Assert.AreEqual(1, entities.GetEntitiesCount(firstDefinition, EntitySearchFlags.NotVisible));
        }
        finally
        {
            entities.Unregister(first);
            entities.Unregister(second);
            UnityEngine.Object.DestroyImmediate(firstObject);
            UnityEngine.Object.DestroyImmediate(secondObject);
        }
    }

    [Test]
    public void EntityTypeAndMetadata_CanBeCombined()
    {
        // Arrange
        var metadata = NewMetadata();
        var expected = Add(new TestEntity { EntityType = EntityTypeEnumerations.Box,
            Description = new EntityDescription(metadata) });
        Add(new TestEntity { Description = new EntityDescription(metadata) });
        Add(new TestEntity { EntityType = EntityTypeEnumerations.Box });

        // Act
        var actual = entities.GetEntities(EntityTypeEnumerations.Box, metadata: metadata);

        // Assert
        CollectionAssert.AreEqual(new[] { expected },
            actual);
        Assert.AreEqual(1, entities.GetEntitiesCount(EntityTypeEnumerations.Box, metadata: metadata));
        Assert.AreEqual(2, entities.GetEntitiesCount(EntityTypeEnumerations.Box));
    }

    [Test]
    public void GenericSearch_IncludesDerivedTypes()
    {
        // Arrange
        Add(new TestEntity());
        var derived = Add(NewHealthEntity(true));

        // Act
        var actual = entities.GetEntities<TestHealthEntity>();

        // Assert
        CollectionAssert.AreEqual(new[] { derived }, actual);
        Assert.AreEqual(2, entities.GetEntities<TestEntity>().Count);
        Assert.AreEqual(1, entities.GetEntitiesCount<TestHealthEntity>(EntitySearchFlags.Alive));
    }

    [Test]
    public void PlayerRegistration_UsesBothTrackersAndOneEntityId()
    {
        // Arrange
        var player = new TestPlayer();

        // Act
        var actual = players.Register(player);

        // Assert
        Assert.IsTrue(actual);
        Assert.IsTrue(entities.Contains(player));
        Assert.IsTrue(players.Contains(player));
        Assert.AreEqual(1, player.EntityIdAssignments);

        // Act
        var actual2 = players.Register(player);

        // Assert
        Assert.IsFalse(actual2);

        // Act
        var actual3 = entities.Register(player);

        // Assert
        Assert.IsFalse(actual3);
        Assert.AreEqual(1, player.EntityIdAssignments);
        Assert.AreEqual(1, entities.GetEntitiesCount(EntityTypeEnumerations.Player));
        Assert.AreEqual(1, entities.GetRegisteredEntityCount(EntityTypeEnumerations.Player));
    }

    [Test]
    public void AlreadyRegisteredEntity_KeepsIdWhenJoiningPlayerTracker()
    {
        // Arrange
        var player = Add(new TestPlayer());
        long id = player.Id;

        // Act
        var actual = players.Register(player);

        // Assert
        Assert.IsTrue(actual);
        Assert.AreEqual(id, player.Id);
        Assert.AreEqual(1, player.EntityIdAssignments);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void RemovingPlayerFromEitherTracker_RemovesBothAndReusesPlayerId(bool throughEntities)
    {
        // Arrange
        var first = new TestPlayer();
        players.Register(first);
        long playerId = first.PlayerId;

        // Act
        if (throughEntities)
            entities.Unregister(first);
        else
            players.Unregister(first);

        // Assert
        Assert.IsFalse(entities.Contains(first));
        Assert.IsFalse(players.Contains(first));
        Assert.AreEqual(0, entities.GetRegisteredEntityCount(EntityTypeEnumerations.Player));

        // Act
        var actual = players.Unregister(first);

        // Assert
        Assert.IsFalse(actual);

        // Act
        var second = new TestPlayer();
        players.Register(second);

        // Assert
        Assert.AreEqual(playerId, second.PlayerId);
        Assert.AreNotEqual(first.Id, second.Id);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void ClearingBothTrackers_DestroysEachObjectOnce(bool entitiesFirst)
    {
        // Arrange
        var entity = Add(new TestEntity());
        var player = new TestPlayer();
        players.Register(player);

        // Act
        if (entitiesFirst)
        {
            entities.Clear();
            players.Clear();
        }
        else
        {
            players.Clear();
            entities.Clear();
        }

        // Assert
        Assert.AreEqual(1, entity.DestroyCalls);
        Assert.AreEqual(1, player.DestroyCalls);
        Assert.AreEqual(0, entities.GetEntitiesCount());
        Assert.AreEqual(0, players.PlayersCount);
        Assert.IsEmpty(entities.RegisteredEntity);
    }

    [Test]
    public void NullIdentityFilter_IsRejected()
    {
        // Act / Assert
        Assert.Throws<ArgumentNullException>(() => entities.GetEntities((Enumeration)null));
        Assert.Throws<ArgumentNullException>(() => entities.GetEntities((IEntityMetadata)null));

        // Act
        var actual = entities.Register(null);

        // Assert
        Assert.IsFalse(actual);
    }

    private T Add<T>(T entity) where T : TestEntity
    {
        Assert.IsTrue(entities.Register(entity));
        return entity;
    }

    private TestHealthEntity NewHealthEntity(bool alive, bool inPool = false)
    {
        var gameObject = new GameObject("EntityTracker health test");
        gameObjects.Add(gameObject);
        gameObject.AddComponent<Entity>();
        var health = gameObject.AddComponent<HealthComponent>();
        var entity = new TestHealthEntity { Health = health, Alive = alive, InPool = inPool };
        health.SetOverrideIsAlive(() => entity.Alive);
        return entity;
    }

    private EntityMetadata NewMetadata()
    {
        var metadata = ScriptableObject.CreateInstance<EntityMetadata>();
        metadataAssets.Add(metadata);
        return metadata;
    }

    private class TestEntity : IEntity
    {
        public long Id { get; private set; }
        public int EntityIdAssignments { get; private set; }
        public int DestroyCalls { get; private set; }
        public EntityDescription Description { get; set; }
        public Enumeration EntityType { get; set; } = EntityTypeEnumerations.Common;
        public bool OnScene { get; set; } = true;
        public bool InPool { get; set; }
        public GameObject gameObject => null;
        public void GenerateId(Func<long> register) { Id = register(); EntityIdAssignments++; }
        public void DestroyEntity() => DestroyEntity(new EntityDestroyOptions());
        public void DestroyEntity(EntityDestroyOptions options) { DestroyCalls++; }
        public TimeLayer GetTimeLayers() => TimeLayer.World;
    }

    private class TestHealthEntity : TestEntity, IHealthProvider
    {
        public HealthComponent Health { get; set; }
        public bool Alive { get; set; }
    }

    private class TestPlayer : TestEntity, IPlayer
    {
        public TestPlayer() { EntityType = EntityTypeEnumerations.Player; }
        public long PlayerId { get; private set; }
        public long Points => 0;
        public int Deaths => 0;
        public int Kills => 0;
        public PlayerType PlayerType => PlayerType.AI;
        public IPlayerTeam PlayerTeam => null;
        public IPlayerStats PlayerStats => null;
        public int HumanId => -1;
        public void GeneratePlayerId(Func<long> register) { PlayerId = register(); }
        public void SetNick(string name) { }
        public void SetTeam(IPlayerTeam team) { }
        public bool AddPlayerItem(IPlayerItem item) => false;
    }
}
#endif
