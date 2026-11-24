using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

/// <summary>
/// Represents the overall payload for triggering an Airflow DAG run.
/// </summary>
public class AirflowDagTriggerPayload
{
    [JsonPropertyName("logical_date")]
    // Automatically sets to current UTC time if not explicitly provided.
    // Airflow uses this for the run's context.
    public DateTime LogicalDate { get; set; } = DateTime.UtcNow;

    [JsonPropertyName("conf")]
    public DagRunConf Conf { get; set; }
}

/// <summary>
/// Represents the 'conf' object within the Airflow DAG trigger payload,
/// focusing on a list of connection IDs.
/// </summary>
public class DagRunConf
{
    [JsonPropertyName("connectionIds")]
    public List<long> ConnectionIds { get; set; } = new List<long>(); // Initialize to avoid null reference

    /// <summary>
    /// Constructor for creating a DagRunConf with a list of connection IDs.
    /// </summary>
    /// <param name="connectionIds">A list of connection ID strings.</param>
    public DagRunConf(List<long> connectionIds)
    {
        ConnectionIds = connectionIds;
    }

    /// <summary>
    /// Constructor for creating a DagRunConf with a single connection ID.
    /// This will be internally converted to a list of one ID.
    /// </summary>
    /// <param name="connectionId">A single connection ID string.</param>
    public DagRunConf(long connectionId)
    {
        ConnectionIds.Add(connectionId);
    }

    // Default constructor for deserialization or if you want to add IDs later
    public DagRunConf() { }
}

// Example Usage in C#:
/*
public class Example
{
    public static string CreatePayloadForMultipleConnections()
    {
        var payload = new AirflowDagTriggerPayload
        {
            Conf = new DagRunConf(new List<string> { "conn_id_alpha", "conn_id_beta" })
        };
        return System.Text.Json.JsonSerializer.Serialize(payload, new JsonSerializerOptions { WriteIndented = true });
    }

    public static string CreatePayloadForSingleConnection()
    {
        // Even for a single connection, it's sent as a list of one,
        // which the Airflow DAG is now designed to handle.
        var payload = new AirflowDagTriggerPayload
        {
            Conf = new DagRunConf("conn_id_gamma")
        };
        return System.Text.Json.JsonSerializer.Serialize(payload, new JsonSerializerOptions { WriteIndented = true });
    }
}
*/
