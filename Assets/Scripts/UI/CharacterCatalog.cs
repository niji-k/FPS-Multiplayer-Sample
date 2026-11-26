using Fps.Protocol;

/// <summary>
/// Characters (A14). Names and stats come from the server's <see cref="GameConfig"/>
/// (ResJoinRoom/ResCreateRoom.game); the defaults below match A14 and are used until a room is joined.
/// The id is sent as character_id; 0 means none.
/// </summary>
public static class CharacterCatalog
{
    public const int Count = 3;

    private static readonly CharacterDef[] Defaults =
    {
        new CharacterDef { CharacterId = 1, Name = "Capsule", MaxHp = 100, MoveSpeed = 5f, Magazine = 12, FireIntervalMs = 250, ReloadMs = 1500, Damage = 20 },
        new CharacterDef { CharacterId = 2, Name = "Cube", MaxHp = 150, MoveSpeed = 4f, Magazine = 6, FireIntervalMs = 500, ReloadMs = 2000, Damage = 35 },
        new CharacterDef { CharacterId = 3, Name = "Cone", MaxHp = 75, MoveSpeed = 6f, Magazine = 20, FireIntervalMs = 120, ReloadMs = 1800, Damage = 10 },
    };

    private static readonly CharacterDef[] Current = (CharacterDef[])Defaults.Clone();

    /// <summary>Raised after <see cref="Apply"/> changed the definitions.</summary>
    public static event System.Action Changed;

    /// <summary>Takes the server's definitions; ids outside 1..Count are ignored.</summary>
    public static void Apply(GameConfig config)
    {
        if (config == null) return;
        foreach (CharacterDef def in config.Characters)
            if (def.CharacterId >= 1 && def.CharacterId <= Count)
                Current[def.CharacterId - 1] = def.Clone();
        Changed?.Invoke();
    }

    /// <summary>Ids are 1..Count. Null for an unknown id.</summary>
    public static CharacterDef Def(uint characterId) =>
        characterId >= 1 && characterId <= Count ? Current[characterId - 1] : null;

    public static string Name(uint characterId)
    {
        CharacterDef def = Def(characterId);
        return def != null && !string.IsNullOrEmpty(def.Name) ? def.Name : $"#{characterId}";
    }
}
