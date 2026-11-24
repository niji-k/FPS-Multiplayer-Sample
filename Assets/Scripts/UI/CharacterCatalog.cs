/// <summary>
/// Placeholder characters for lobby selection (task C4). The id is sent as character_id
/// (P3); 0 means none. Real characters come with C8.
/// </summary>
public static class CharacterCatalog
{
    private static readonly string[] Names = { "Alpha", "Bravo", "Charlie" };

    public static int Count => Names.Length;

    /// <summary>Ids are 1..Count.</summary>
    public static string Name(uint characterId) =>
        characterId >= 1 && characterId <= Names.Length ? Names[characterId - 1] : $"#{characterId}";
}
