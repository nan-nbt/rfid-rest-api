using System.Text.Json.Serialization;

namespace RFIDAPI.Models;

public class UhfTagInfo
{
    [JsonPropertyOrder(4)]
    public string Pc { get; set; } = string.Empty;

    [JsonPropertyOrder(1)]
    public string Epc { get; set; } = string.Empty;

    [JsonPropertyOrder(0)]
    public string Tid { get; set; } = string.Empty;

    [JsonPropertyOrder(5)]
    public string User { get; set; } = string.Empty;

    [JsonPropertyOrder(2)]
    public string Ant { get; set; } = string.Empty;

    [JsonPropertyOrder(3)]
    public string Rssi { get; set; } = string.Empty;

    [JsonPropertyOrder(6)]
    public string Sensor { get; set; } = string.Empty;

}
