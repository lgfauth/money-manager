using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Enums;
using MoneyManager.Domain.Exceptions;
using MoneyManager.Domain.Interfaces;

namespace MoneyManager.Application.Services;

/// <summary>
/// Tokens de uso único enviados por e-mail (<c>user_tokens</c>): 32 bytes aleatórios em Base64Url no
/// link e só o hash SHA-256 no banco. Usado pela confirmação de e-mail, pela recuperação de senha e
/// (reutilizável, sem consumo) pela desativação dos lembretes de ausência.
/// </summary>
public interface IUserTokenService
{
    /// <summary>
    /// Invalida os tokens ainda válidos do usuário com a finalidade, grava um novo e devolve o token
    /// em texto claro (só para montar o link; nunca é gravado nem registrado no log).
    /// </summary>
    Task<string> IssueAsync(string userId, UserTokenPurpose purpose, string email, TimeSpan validity);

    /// <summary>Token do link com a finalidade, em qualquer situação; <c>null</c> se desconhecido.</summary>
    Task<UserToken?> FindAsync(string rawToken, UserTokenPurpose purpose);

    /// <summary>
    /// Marca o token como usado. Lança <see cref="UserTokenException"/> se ele já foi usado, foi
    /// invalidado ou venceu (inclusive se outra requisição o consumiu ao mesmo tempo).
    /// </summary>
    Task ConsumeAsync(UserToken token);

    /// <summary>Invalida todos os tokens ainda válidos do usuário com a finalidade.</summary>
    Task InvalidateAllAsync(string userId, UserTokenPurpose purpose);

    /// <summary>
    /// Grava um token reutilizável e devolve o texto claro (só para o link). Diferente de
    /// <see cref="IssueAsync"/>, não invalida os tokens anteriores: cada link vale até vencer.
    /// </summary>
    Task<string> IssueReusableAsync(string userId, UserTokenPurpose purpose, string email, TimeSpan validity);

    /// <summary>
    /// Token reutilizável do link com a finalidade, sem marcar uso. Lança
    /// <see cref="UserTokenException"/> se ele for desconhecido, de outra finalidade, invalidado ou
    /// vencido.
    /// </summary>
    Task<UserToken> ValidateReusableAsync(string rawToken, UserTokenPurpose purpose);
}

public class UserTokenService : IUserTokenService
{
    /// <summary>Bytes aleatórios do token (256 bits).</summary>
    public const int TokenBytes = 32;

    private readonly IUnitOfWork _unitOfWork;
    private readonly TimeProvider _timeProvider;

    public UserTokenService(IUnitOfWork unitOfWork, TimeProvider timeProvider)
    {
        _unitOfWork = unitOfWork;
        _timeProvider = timeProvider;
    }

    public async Task<string> IssueAsync(string userId, UserTokenPurpose purpose, string email, TimeSpan validity)
    {
        EnsureIssueArguments(userId, email, validity);

        // Um novo envio substitui os anteriores: só o link mais recente vale
        await _unitOfWork.UserTokens.InvalidateActiveAsync(userId, purpose, Now);

        return await AddTokenAsync(userId, purpose, email, validity);
    }

    public async Task<string> IssueReusableAsync(string userId, UserTokenPurpose purpose, string email, TimeSpan validity)
    {
        EnsureIssueArguments(userId, email, validity);
        return await AddTokenAsync(userId, purpose, email, validity);
    }

    public async Task<UserToken> ValidateReusableAsync(string rawToken, UserTokenPurpose purpose)
    {
        var token = await FindAsync(rawToken, purpose) ?? throw UserTokenException.Invalid();
        if (token.InvalidatedAt.HasValue)
            throw UserTokenException.Invalid();
        if (token.ExpiresAt <= Now)
            throw UserTokenException.Expired();
        return token;
    }

    private static void EnsureIssueArguments(string userId, string email, TimeSpan validity)
    {
        if (string.IsNullOrWhiteSpace(userId))
            throw new ArgumentException("O usuário do token é obrigatório.", nameof(userId));
        if (string.IsNullOrWhiteSpace(email))
            throw new ArgumentException("O e-mail do token é obrigatório.", nameof(email));
        if (validity <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(validity), "A validade do token deve ser positiva.");
    }

    private async Task<string> AddTokenAsync(string userId, UserTokenPurpose purpose, string email, TimeSpan validity)
    {
        var now = Now;
        var rawToken = GenerateToken();
        await _unitOfWork.UserTokens.AddAsync(new UserToken
        {
            UserId = userId,
            Purpose = purpose,
            TokenHash = Hash(rawToken),
            Email = email,
            ExpiresAt = now + validity,
            CreatedAt = now,
        });

        return rawToken;
    }

    public async Task<UserToken?> FindAsync(string rawToken, UserTokenPurpose purpose)
    {
        if (string.IsNullOrWhiteSpace(rawToken))
            return null;

        var token = await _unitOfWork.UserTokens.GetByHashAsync(Hash(rawToken.Trim()));
        return token?.Purpose == purpose ? token : null;
    }

    public async Task ConsumeAsync(UserToken token)
    {
        var now = Now;
        EnsureUsable(token, now);

        if (await _unitOfWork.UserTokens.TryConsumeAsync(token.Id, now))
        {
            token.UsedAt = now;
            return;
        }

        // Perdeu a corrida ou o token mudou depois da leitura: devolve o motivo atual
        var current = await _unitOfWork.UserTokens.GetByIdAsync(token.Id)
            ?? throw UserTokenException.Invalid();
        EnsureUsable(current, now);
        throw UserTokenException.Used();
    }

    public Task InvalidateAllAsync(string userId, UserTokenPurpose purpose)
        => _unitOfWork.UserTokens.InvalidateActiveAsync(userId, purpose, Now);

    /// <summary>Token novo: <see cref="TokenBytes"/> bytes aleatórios em Base64Url (seguro em URL).</summary>
    public static string GenerateToken()
        => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(TokenBytes));

    /// <summary>Hash SHA-256 do token, em hexadecimal minúsculo, como é guardado no banco.</summary>
    public static string Hash(string rawToken)
        => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(rawToken)));

    private DateTime Now => _timeProvider.GetUtcNow().UtcDateTime;

    private static void EnsureUsable(UserToken token, DateTime nowUtc)
    {
        if (token.UsedAt.HasValue)
            throw UserTokenException.Used();
        if (token.InvalidatedAt.HasValue)
            throw UserTokenException.Invalid();
        if (token.ExpiresAt <= nowUtc)
            throw UserTokenException.Expired();
    }
}
