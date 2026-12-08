using FluentValidation;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MoneyManager.Application.DTOs.Request;
using MoneyManager.Application.Services;
using MoneyManager.Domain.Entities;
using MoneyManager.Presentation.Extensions;

namespace MoneyManager.Presentation.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize]
public class SettingsController : ControllerBase
{
    private readonly IUserSettingsService _userSettingsService;
    private readonly IValidator<UpdateInactivityRemindersRequestDto> _inactivityRemindersValidator;

    public SettingsController(
        IUserSettingsService userSettingsService,
        IValidator<UpdateInactivityRemindersRequestDto> inactivityRemindersValidator)
    {
        _userSettingsService = userSettingsService;
        _inactivityRemindersValidator = inactivityRemindersValidator;
    }

    [HttpGet]
    public async Task<IActionResult> GetSettings()
    {
        var userId = HttpContext.GetUserId();
        var settings = await _userSettingsService.GetSettingsAsync(userId);
        return Ok(settings);
    }

    [HttpPut]
    public async Task<IActionResult> UpdateSettings([FromBody] UserSettings settings)
    {
        var userId = HttpContext.GetUserId();
        var updatedSettings = await _userSettingsService.UpdateSettingsAsync(userId, settings);
        return Ok(updatedSettings);
    }

    /// <summary>Ativa ou desativa os lembretes de ausência por e-mail (especificação 014).</summary>
    [HttpPut("inactivity-reminders")]
    public async Task<IActionResult> UpdateInactivityReminders([FromBody] UpdateInactivityRemindersRequestDto request)
    {
        var validation = await _inactivityRemindersValidator.ValidateAsync(request);
        if (!validation.IsValid)
            return this.ApiValidationError(validation.Errors);

        var userId = HttpContext.GetUserId();
        var result = await _userSettingsService.SetInactivityRemindersAsync(userId, request.Enabled!.Value);
        return Ok(result);
    }
}
