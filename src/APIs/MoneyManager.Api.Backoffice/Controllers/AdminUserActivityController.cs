using FluentValidation;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MoneyManager.Api.Administration.Models;
using MoneyManager.Application.DTOs.Request;
using MoneyManager.Application.DTOs.Response;
using MoneyManager.Application.Services;

namespace MoneyManager.Api.Administration.Controllers;

/// <summary>
/// Uso dos usuários (especificação 012): presença, faixas de inatividade e resumo. Somente leitura,
/// para qualquer papel.
/// </summary>
[ApiController]
[Route("api/admin/user-activity")]
[Authorize(Policy = AdminPolicies.Viewer)]
public sealed class AdminUserActivityController : ControllerBase
{
    private readonly IUserActivityAdminService _activityService;
    private readonly IValidator<UserActivityListRequestDto> _validator;

    public AdminUserActivityController(
        IUserActivityAdminService activityService,
        IValidator<UserActivityListRequestDto> validator)
    {
        _activityService = activityService;
        _validator = validator;
    }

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
}
