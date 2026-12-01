using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace MoneyManager.Domain.Entities;

/// <summary>
/// Configurações do assistente editáveis pelo operador no Backoffice. Documento único
/// (<see cref="SingletonId"/>) na coleção <c>assistant_settings</c>; global, sem usuário.
/// Os padrões abaixo são os da criação inicial: o assistente nasce desligado.
/// </summary>
[BsonIgnoreExtraElements]
public class AssistantSettings
{
    /// <summary>Identificador fixo do documento único.</summary>
    public const string SingletonId = "global";

    [BsonId]
    public string Id { get; set; } = SingletonId;

    /// <summary>Liga/desliga global. Desligado, o assistente recusa perguntas.</summary>
    [BsonElement("enabled")]
    public bool Enabled { get; set; }

    /// <summary>Modelo usado nas respostas; precisa estar na tabela de preços da configuração.</summary>
    [BsonElement("model")]
    public string Model { get; set; } = string.Empty;

    /// <summary>Perguntas por usuário por dia (calendário de Brasília).</summary>
    [BsonElement("dailyQuota")]
    public int DailyQuota { get; set; } = 5;

    /// <summary>Teto de custo do mês (calendário de Brasília); atingido, o assistente para até o mês seguinte.</summary>
    [BsonElement("monthlyCostCapUsd")]
    [BsonRepresentation(BsonType.Decimal128)]
    public decimal MonthlyCostCapUsd { get; set; } = 10m;

    /// <summary>Taxa de erro do dia, em porcentagem, acima da qual o Dashboard mostra alerta.</summary>
    [BsonElement("errorAlertThresholdPercent")]
    public int ErrorAlertThresholdPercent { get; set; } = 10;

    /// <summary>Operador que fez a última alteração (ou <c>system</c> na criação inicial).</summary>
    [BsonElement("updatedBy")]
    public string UpdatedBy { get; set; } = string.Empty;

    [BsonElement("updatedAt")]
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}
