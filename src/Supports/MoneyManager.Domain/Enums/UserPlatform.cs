namespace MoneyManager.Domain.Enums;

/// <summary>
/// Tipo de dispositivo do último acesso, derivado do User-Agent no momento do acesso.
/// </summary>
public enum UserPlatform
{
    Unknown = 0,
    Desktop = 1,
    Mobile = 2
}
