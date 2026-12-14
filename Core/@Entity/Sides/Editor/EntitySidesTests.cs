#if PRSDK_TESTS
using NUnit.Framework;

/// <summary>
/// Решение «свой-чужой»: урон, враг, команды и матрица.
/// </summary>
/// <remarks>
/// Проверяется чистое решение (<see cref="EntitySides.ResolveDamage"/>,
/// <see cref="EntitySides.ResolveEnemy"/>) со своими настройками, без сцены и ассета проекта.
/// </remarks>
public class EntitySidesTests
{
    private static readonly Enumeration Players = EntitySideEnumerations.Players;
    private static readonly Enumeration Bots = EntitySideEnumerations.Bots;
    private static readonly Enumeration Breakables = EntitySideEnumerations.Breakables;

    private EntitySidesSettings settings;

    [SetUp]
    public void SetUp()
    {
        settings = new EntitySidesSettings();
    }

    [Test]
    public void EmptyMatrix_EveryoneHitsEveryone()
    {
        // Act
        EntitySideDamage playerVsBot = Damage(Players, Bots);

        // Assert
        Assert.AreEqual(EntitySideDamage.Hit, playerVsBot);

        // Act
        EntitySideDamage botVsBreakable = Damage(Bots, Breakables);

        // Assert
        Assert.AreEqual(EntitySideDamage.Hit, botVsBreakable);
    }

    [Test]
    public void MissingOrDisabledSettings_AlwaysHit()
    {
        // Arrange
        settings.Matrix.Set(Players, Bots, EntitySideDamage.Block);
        settings.SetEnabled(false);

        // Act
        EntitySideDamage disabled = Damage(Players, Bots);

        // Assert
        Assert.AreEqual(EntitySideDamage.Hit, disabled);

        // Act
        EntitySideDamage missing = EntitySides.ResolveDamage(null, Players, Bots, EntityTeamRelation.None);

        // Assert
        Assert.AreEqual(EntitySideDamage.Hit, missing);
    }

    [Test]
    public void MatrixCell_IsSymmetric()
    {
        // Arrange
        settings.Matrix.Set(Bots, Breakables, EntitySideDamage.NoDamage);

        // Act
        EntitySideDamage forward = Damage(Bots, Breakables);

        // Assert
        Assert.AreEqual(EntitySideDamage.NoDamage, forward);

        // Act
        EntitySideDamage reverse = Damage(Breakables, Bots);

        // Assert
        Assert.AreEqual(EntitySideDamage.NoDamage, reverse);
    }

    [Test]
    public void MatrixCell_SetToHit_RemovesCell()
    {
        // Arrange
        settings.Matrix.Set(Players, Bots, EntitySideDamage.Block);

        // Act
        settings.Matrix.Set(Bots, Players, EntitySideDamage.Hit);
        EntitySideDamage damage = Damage(Players, Bots);

        // Assert
        Assert.AreEqual(EntitySideDamage.Hit, damage);
    }

    [Test]
    public void SameTeam_BlockedWithoutFriendlyFire_HitWithIt()
    {
        // Act
        EntitySideDamage withoutFriendlyFire = Damage(Players, Players, EntityTeamRelation.SameTeam);

        // Assert
        Assert.AreEqual(EntitySideDamage.Block, withoutFriendlyFire);

        // Arrange
        settings.SetFriendlyFire(true);

        // Act
        EntitySideDamage withFriendlyFire = Damage(Players, Players, EntityTeamRelation.SameTeam);

        // Assert
        Assert.AreEqual(EntitySideDamage.Hit, withFriendlyFire);
    }

    [Test]
    public void Teams_OverrideMatrix()
    {
        // Arrange
        settings.Matrix.Set(Players, Bots, EntitySideDamage.Block);

        // Act
        EntitySideDamage damage = Damage(Players, Bots, EntityTeamRelation.OtherTeam);

        // Assert
        Assert.AreEqual(EntitySideDamage.Hit, damage);
    }

    [Test]
    public void Teammate_IsNotEnemy_EvenWithFriendlyFire()
    {
        // Arrange
        settings.SetFriendlyFire(true);

        // Act
        bool isEnemy = Enemy(Players, Players, EntityTeamRelation.SameTeam);

        // Assert
        Assert.IsFalse(isEnemy);
    }

    [Test]
    public void OtherTeam_IsEnemy_EvenIfMatrixBlocks()
    {
        // Arrange
        settings.Matrix.Set(Players, Bots, EntitySideDamage.Block);

        // Act
        bool isEnemy = Enemy(Players, Bots, EntityTeamRelation.OtherTeam);

        // Assert
        Assert.IsTrue(isEnemy);
    }

    [Test]
    public void WithoutTeams_EnemyOnlyWhenHitDealsDamage()
    {
        // Arrange
        settings.Matrix.Set(Players, Bots, EntitySideDamage.NoDamage);
        settings.Matrix.Set(Players, Breakables, EntitySideDamage.Block);

        // Act
        bool playerVsBot = Enemy(Players, Bots);

        // Assert
        Assert.IsFalse(playerVsBot);

        // Act
        bool playerVsBreakable = Enemy(Players, Breakables);

        // Assert
        Assert.IsFalse(playerVsBreakable);

        // Act
        bool botVsBreakable = Enemy(Bots, Breakables);

        // Assert
        Assert.IsTrue(botVsBreakable);
    }

    [Test]
    public void EntityTypeSide_MappedOrDefault()
    {
        // Arrange
        settings.SetEntityTypeSide(EntityTypeEnumerations.Box, Breakables);

        // Act
        var mappedSide = settings.GetEntityTypeSide(EntityTypeEnumerations.Box);

        // Assert
        Assert.AreEqual(Breakables, mappedSide);

        // Act
        var defaultSide = settings.GetEntityTypeSide(EntityTypeEnumerations.Common);

        // Assert
        Assert.AreEqual(EntitySideEnumerations.Neutral, defaultSide);
    }

    [Test]
    public void EntityTypeSide_SetAgain_Replaces()
    {
        // Arrange
        settings.SetEntityTypeSide(EntityTypeEnumerations.Box, Breakables);

        // Act
        settings.SetEntityTypeSide(EntityTypeEnumerations.Box, EntitySideEnumerations.Monsters);
        var side = settings.GetEntityTypeSide(EntityTypeEnumerations.Box);

        // Assert
        Assert.AreEqual(EntitySideEnumerations.Monsters, side);
    }

    [Test]
    public void PlayerSide_ByPlayerType()
    {
        // Act
        var humanSide = settings.GetPlayerSide(PlayerType.Human);

        // Assert
        Assert.AreEqual(Players, humanSide);

        // Act
        var botSide = settings.GetPlayerSide(PlayerType.AI);

        // Assert
        Assert.AreEqual(Bots, botSide);

        // Act
        var npcSide = settings.GetPlayerSide(PlayerType.NPC);

        // Assert
        Assert.AreEqual(EntitySideEnumerations.Npc, npcSide);
    }

    private EntitySideDamage Damage(Enumeration attacker, Enumeration victim,
        EntityTeamRelation team = EntityTeamRelation.None)
    {
        return EntitySides.ResolveDamage(settings, attacker, victim, team);
    }

    private bool Enemy(Enumeration first, Enumeration second, EntityTeamRelation team = EntityTeamRelation.None)
    {
        return EntitySides.ResolveEnemy(settings, first, second, team);
    }
}
#endif
