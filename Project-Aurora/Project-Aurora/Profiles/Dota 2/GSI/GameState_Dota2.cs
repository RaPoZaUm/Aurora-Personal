using System.Text.Json.Serialization;
using AuroraRgb.Profiles.Dota_2.GSI.Nodes;
using AuroraRgb.Utils;

namespace AuroraRgb.Profiles.Dota_2.GSI;

/// <summary>
/// A class representing various information retaining to Game State Integration of Dota 2
/// </summary>
public partial class GameStateDota2 : GameState
{
    public static readonly GameStateDota2 Default = new();

    /// <summary>
    /// Information about GSI authentication
    /// </summary>
    [JsonConverter(typeof(LenientObjectConverter<AuthDota2>))]
    public AuthDota2 Auth { get; set; } = AuthDota2.Default;

    /// <summary>
    /// Information about the provider of this GameState
    /// </summary>
    [JsonConverter(typeof(LenientObjectConverter<ProviderValve>))]
    public ProviderValve Provider { get; set; } = ProviderValve.Default;

    /// <summary>
    /// Information about the current map
    /// </summary>
    [JsonConverter(typeof(LenientObjectConverter<Map_Dota2>))]
    public Map_Dota2 Map { get; set; } = Map_Dota2.Default;

    /// <summary>
    /// Information about the local player
    /// </summary>
    [JsonConverter(typeof(LenientObjectConverter<PlayerDota2>))]
    public PlayerDota2 Player { get; set; } = PlayerDota2.Default;

    /// <summary>
    /// Information about the local player's hero
    /// </summary>
    [JsonConverter(typeof(LenientObjectConverter<HeroDota2>))]
    public HeroDota2 Hero { get; set; } = HeroDota2.Default;

    /// <summary>
    /// Information about the local player's hero abilities
    /// </summary>
    [Range(0, 5)]
    [JsonConverter(typeof(LenientObjectConverter<AbilitiesDota2>))]
    public AbilitiesDota2 Abilities { get; set; } = AbilitiesDota2.Default;

    /// <summary>
    /// Information about the local player's hero items
    /// </summary>
    [JsonConverter(typeof(LenientObjectConverter<ItemsDota2>))]
    public ItemsDota2 Items { get; set; } = ItemsDota2.Default;

    /// <summary>
    /// A previous GameState
    /// </summary>
    public GameStateDota2? Previously { get; set; }
}