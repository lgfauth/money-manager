using FluentValidation;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MoneyManager.Api.Administration.Models;
using MoneyManager.Api.Administration.Services;
using MoneyManager.Application.DTOs.Request;
using MoneyManager.Application.DTOs.Response;
using MoneyManager.Application.Services;
using MoneyManager.Domain.Exceptions;

namespace MoneyManager.Api.Administration.Controllers;

/// <summary>
/// Uso dos usuários (especificação 012): presença, faixas de inatividade e resumo, e as informações
/// para decidir a exclusão de uma conta inativa (especificação 015), para qualquer papel. O pedido de
/// exclusão é só para Admin e fica registrado na auditoria, sem o e-mail digitado.
/// </summary>
[ApiController]
[Route("api/admin/user-activity")]
[Authorize(Policy = AdminPolicies.Viewer)]
public sealed class AdminUserActivityController : ControllerBase
{
    public const string RequestDeletionAction = "user-activity/inactive-deletion";

    private readonly IUserActivityAdminService _activityService;
    private readonly IValidator<UserActivityListRequestDto> _validator;
    private readonly IInactiveAccountDeletionAdminService _deletionService;
    private readonly IValidator<InactiveAccountDeletionRequestDto> _deletionRequestValidator;
    private readonly IAdminAuditRecorder _auditRecorder;
    private readonly ILogger<AdminUserActivityController> _logger;

    public AdminUserActivityController(
        IUserActivityAdminService activityService,
        IValidator<UserActivityListRequestDto> validator,
        IInactiveAccountDeletionAdminService deletionService,
        IValidator<InactiveAccountDeletionRequestDto> deletionRequestValidator,
        IAdminAuditRecorder auditRecorder,
        ILogger<AdminUserActivityController> logger)
    {
        _activityService = activityService;
        _validator = validator;
        _deletionService = deletionService;
        _deletionRequestValidator = deletionRequestValidator;
        _auditRecorder = auditRecorder;
        _logger = logger;
    }

    private string OperatorUsername => User.Identity?.Name ?? "unknown";

    /// <summary>
    /// Listagem paginada no servidor com filtro por faixa (<c>all</c>, <c>last30</c>, <c>30to45</c>,
    /// <c>45to60</c>, <c>over60</c>, <c>noRecord</c>) e busca por nome ou e-mail.
    /// </summary>
    [HttpGet]
    public async Task<ActionResult<UserActivityListResponseDto>> GetAll([FromQuery] UserActivityListRequestDto request)
    {
        var validation = await _validator.ValidateAsync(request);
        if (!validation.IsValid)
            return BadRequest(new { message = "Filtros inválidos", errors = validation.Errors.Select(e => e.ErrorMessage) });

        return Ok(await _activityService.GetUserActivityAsync(request));
    }

    /// <summary>
    /// Se a conta pode ser excluída por inatividade (e, se não, o motivo), a quantidade de
    /// documentos por coleção e o total, e se há conexão bancária ativa. As contagens são feitas na
    /// hora, no banco. <c>404</c> para usuário inexistente ou excluído.
    /// </summary>
    [HttpGet("{userId}/deletion-info")]
    public async Task<ActionResult<InactiveAccountDeletionInfoResponseDto>> GetDeletionInfo(string userId)
    {
        var info = await _deletionService.GetDeletionInfoAsync(userId);
        if (info is null)
            return NotFound(new { message = "Usuário não encontrado" });

        return Ok(info);
    }

    /// <summary>
    /// Pede a exclusão de uma conta inativa; o Worker executa em seguida. Exige o e-mail do usuário
    /// digitado e o motivo. <c>200</c> com o pedido criado ou o ativo já existente
    /// (<c>alreadyQueued</c>); <c>400</c> para entrada inválida, conta não elegível (com o código da
    /// regra) ou e-mail diferente; <c>404</c> para usuário inexistente ou excluído. Aceito ou recusado
    /// pela regra, o pedido entra na auditoria com o motivo, nunca com o e-mail digitado.
    /// </summary>
    [HttpPost("{userId}/inactive-deletion")]
    [Authorize(Policy = AdminPolicies.Admin)]
    public async Task<ActionResult<InactiveAccountDeletionRequestResponseDto>> RequestInactiveDeletion(
        string userId, [FromBody] InactiveAccountDeletionRequestDto? request)
    {
        request ??= new InactiveAccountDeletionRequestDto();
        var validation = await _deletionRequestValidator.ValidateAsync(request);
        if (!validation.IsValid)
            return BadRequest(new { message = "Pedido de exclusão inválido", errors = validation.Errors.Select(e => e.ErrorMessage) });

        // Só o motivo vai para a auditoria; o e-mail digitado nunca é registrado
        var parameters = new { reason = request.Reason.Trim() };

        try
        {
            var created = await _deletionService.RequestDeletionAsync(userId, request, OperatorUsername);
            await AuditAsync(userId, parameters, isSuccess: true,
                result: new { requestId = created.RequestId, status = created.Status, alreadyQueued = created.AlreadyQueued });

            return Ok(created);
        }
        catch (KeyNotFoundException)
        {
            await AuditAsync(userId, parameters, isSuccess: false, result: null,
                errorMessage: nameof(InactiveAccountDeletionEligibility.UserNotFound));
            return NotFound(new { message = "Usuário não encontrado" });
        }
        catch (InactiveAccountDeletionRejectedException ex)
        {
            await AuditAsync(userId, parameters, isSuccess: false, result: new { code = ex.Code }, errorMessage: ex.Code);
            return BadRequest(new { message = ex.Message, code = ex.Code, deletionEligibleAt = ex.DeletionEligibleAt });
        }
        catch (Exception ex)
        {
            _logger.LogError(
                "Erro ao registrar o pedido de exclusão de conta inativa ({ErrorType}). UserId: {UserId}",
                ex.GetType().Name, userId);
            await AuditAsync(userId, parameters, isSuccess: false, result: null, errorMessage: ex.GetType().Name);
            return StatusCode(StatusCodes.Status500InternalServerError,
                new { message = "Erro ao registrar o pedido de exclusão. Tente novamente." });
        }
    }

    private Task AuditAsync(string userId, object parameters, bool isSuccess, object? result, string? errorMessage = null)
        => _auditRecorder.RecordAsync(
            action: RequestDeletionAction,
            operatorUsername: OperatorUsername,
            targetUserId: userId,
            parameters: parameters,
            isSuccess: isSuccess,
            result: result,
            errorMessage: errorMessage);
}
