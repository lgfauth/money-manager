using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MoneyManager.Application.DTOs.Request;
using MoneyManager.Application.Services;
using MoneyManager.Presentation.Extensions;
using MoneyManager.Presentation.Middlewares;

namespace MoneyManager.Presentation.Controllers;

[ApiController]
[Route("api/[controller]")]
public class AccountDeletionController : ControllerBase
{
    private readonly IAccountDeletionService _accountDeletionService;
    private readonly ITokenBlacklistService _blacklist;

    public AccountDeletionController(IAccountDeletionService accountDeletionService, ITokenBlacklistService blacklist)
    {
        _accountDeletionService = accountDeletionService;
        _blacklist = blacklist;
    }

    [HttpGet("test")]
    public IActionResult Test()
    {
        return Ok(new
        {
            message = "AccountDeletion controller is working",
            timestamp = DateTime.UtcNow
        });
    }

    [HttpGet("data-count")]
    [Authorize]
    [AllowUnconfirmedEmail]
    public async Task<IActionResult> GetDataCount()
    {
        var userId = HttpContext.GetUserId();

        if (string.IsNullOrEmpty(userId))
            return this.ApiUnauthorized("Usuário não autenticado");

        var count = await _accountDeletionService.GetUserDataCountAsync(userId);

        return Ok(new
        {
            totalRecords = count,
            message = $"Você possui {count} registros que serão permanentemente excluídos."
        });
    }

    [HttpPost("delete-account")]
    [Authorize]
    [AllowUnconfirmedEmail]
    public async Task<IActionResult> DeleteAccount([FromBody] DeleteAccountRequestDto request)
    {
        var userId = HttpContext.GetUserId();

        if (request.ConfirmationText != "DELETAR MINHA CONTA")
            return this.ApiBadRequest("Texto de confirmação incorreto");

        var result = await _accountDeletionService.DeleteUserAccountAsync(userId, request.Password);

        if (result)
        {
            // O usuário não existe mais: encerra a sessão como no logout (token revogado e cookies removidos)
            HttpContext.EndSession(_blacklist);

            return Ok(new
            {
                message = "Conta deletada com sucesso",
                deleted = true
            });
        }

        return this.ApiBadRequest("Erro ao deletar conta");
    }
}
