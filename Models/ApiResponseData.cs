using System.Text.Json.Serialization;

namespace RFIDAPI.Models;

public class DeviceConnectionData
{
    [JsonPropertyName("device_address")]
    public string DeviceAddress { get; set; } = string.Empty;

    [JsonPropertyName("connection_id")]
    public string? ConnectionId { get; set; }

    [JsonPropertyName("message")]
    public string Message { get; set; } = string.Empty;
}

public class TagOperationData
{
    [JsonPropertyName("epc")]
    public string Epc { get; set; } = string.Empty;

    [JsonPropertyName("message")]
    public string Message { get; set; } = string.Empty;
}

public class PowerData
{
    [JsonPropertyName("power")]
    public int Power { get; set; }

    [JsonPropertyName("message")]
    public string Message { get; set; } = string.Empty;
}

public class AntennaData
{
    [JsonPropertyName("antennas")]
    public int[] Antennas { get; set; } = [];

    [JsonPropertyName("message")]
    public string Message { get; set; } = string.Empty;
}

public class MaskData
{
    [JsonPropertyName("memory_bank")]
    public int MemoryBank { get; set; }

    [JsonPropertyName("match_bytes")]
    public string MatchBytes { get; set; } = string.Empty;

    [JsonPropertyName("message")]
    public string Message { get; set; } = string.Empty;
}

public class UnmaskData
{
    [JsonPropertyName("memory_bank")]
    public int MemoryBank { get; set; }

    [JsonPropertyName("message")]
    public string Message { get; set; } = string.Empty;
}

public class MessageData
{
    [JsonPropertyName("message")]
    public string Message { get; set; } = string.Empty;
}

