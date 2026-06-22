/*
SPDX-License-Identifier: GPL-3.0-or-later
Copyright (c) 2026 RussDev7
This file is part of https://github.com/RussDev7/CMZToMCWorldConverter - see LICENSE for details.
*/

namespace CMZToMCWorldConverter.CastleMinerZ
{
    #region CMZ Block Types

    /// <summary>
    /// CastleMiner Z block IDs as stored in CMZ chunk delta entries.
    /// </summary>
    /// <remarks>
    /// Do not reorder these values. The converter reads the numeric ID directly from CMZ chunk .dat files.
    /// </remarks>
    public enum CmzBlockType
    {
        Empty,
        Dirt,
        Grass,
        Sand,
        Lantern,
        FixedLantern,
        Rock,
        GoldOre,
        IronOre,
        CopperOre,
        CoalOre,
        DiamondOre,
        SurfaceLava,
        DeepLava,
        Bedrock,
        Snow,
        Ice,
        Log,
        Leaves,
        Wood,
        BloodStone,
        SpaceRock,
        IronWall,
        CopperWall,
        GoldenWall,
        DiamondWall,
        Torch,
        TorchPOSX,
        TorchNEGZ,
        TorchNEGX,
        TorchPOSZ,
        TorchPOSY,
        TorchNEGY,
        Crate,
        NormalLowerDoorClosedZ,
        NormalLowerDoorClosedX,
        NormalLowerDoor,
        NormalUpperDoorClosed,
        NormalLowerDoorOpenZ,
        NormalLowerDoorOpenX,
        NormalUpperDoorOpen,
        TNT,
        C4,
        Slime,
        SpaceRockInventory,
        GlassBasic,
        GlassIron,
        GlassStrong,
        GlassMystery,
        CrateStone,
        CrateCopper,
        CrateIron,
        CrateGold,
        CrateDiamond,
        CrateBloodstone,
        CrateSafe,
        SpawnPointBasic,
        SpawnPointBuilder,
        SpawnPointCombat,
        SpawnPointExplorer,
        StrongLowerDoorClosedZ,
        StrongLowerDoorClosedX,
        StrongLowerDoor,
        StrongUpperDoorClosed,
        StrongLowerDoorOpenZ,
        StrongLowerDoorOpenX,
        StrongUpperDoorOpen,
        LanternFancy,
        TurretBlock,
        LootBlock,
        LuckyLootBlock,
        BombBlock,
        EnemySpawnOn,
        EnemySpawnOff,
        EnemySpawnRareOn,
        EnemySpawnRareOff,
        EnemySpawnAltar,
        TeleportStation,
        CraftingStation,
        HellForge,
        AlienSpawnOn,
        AlienSpawnOff,
        HellSpawnOn,
        HellSpawnOff,
        BossSpawnOn,
        BossSpawnOff,
        EnemySpawnDim,
        EnemySpawnRareDim,
        AlienSpawnDim,
        HellSpawnDim,
        BossSpawnDim,
        AlienHordeOn,
        AlienHordeOff,
        AlienHordeDim,
        NumberOfBlocks,

        // Alias used by some CMZ enum references.
        Uninitialized = 94
    }
    #endregion
}