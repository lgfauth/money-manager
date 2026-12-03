using FluentValidation;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MoneyManager.Application.DTOs.Request;
using MoneyManager.Application.Services;
using MoneyManager.Application.Validators;
using MoneyManager.Domain.Enums;
using MoneyManager.Domain.Exceptions;
using MoneyManager.Presentation.Extensions;

namespace MoneyManager.Presentation.Controllers;

/// <summary>
/// Importação de extrato de conta bancária: contas elegíveis, envio (OFX lido na própria requisição e já pronto
/// para revisão, <c>201</c>; PDF, imagens e planilha na fila do Worker, <c>202</c>), acompanhamento, confirmação
/// e descarte.
/// </summary>
[ApiController]
[Route("api/account-statement-imports")]
[Authorize]
public class AccountStatementImportsController : ControllerBase
{
    private readonly IAccountStatementImportService _service;
    private readonly IValidator<CreateStatementImportRequestDto> _validator;
    private readonly IValidator<ConfirmStatementImportRequestDto> _confirmValidator;

    public AccountStatementImportsController(
        IAccountStatementImportService service,
        IValidator<CreateStatementImportRequestDto> validator,
        IValidator<ConfirmStatementImportRequestDto> confirmValidator)
    {
        _service = service;
        _validator = validator;
        _confirmValidator = confirmValidator;
    }

    [HttpPost]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(CreateStatementImportValidator.MaxRequestBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = CreateStatementImportValidator.MaxRequestBytes)]
    public async Task<IActionResult> Create([FromForm] string? accountId, [FromForm] List<IFormFile>? files)
    {
        var request = new CreateStatementImportRequestDto { AccountId = accountId ?? string.Empty };
        foreach (var file in files ?? [])
        {
            using var ms = new MemoryStream();
            await file.CopyToAsync(ms);
            request.Files.Add(new StatementImportUploadFileRequestDto
            {
                FileName = file.FileName,
                ContentType = file.ContentType ?? string.Empty,
                Content = ms.ToArray()
            });
        }

        var validation = await _validator.ValidateAsync(request);
        if (!validation.IsValid)
            return this.ApiValidationError(validation.Errors, "Arquivo do extrato inválido.");

        try
        {
            var result = await _service.CreateAsync(HttpContext.GetUserId(), request);
            var location = $"/api/account-statement-imports/{result.Id}";

            // Na fila do Worker (PDF, imagens e planilha): aceito, ainda sem revisão
            return result.Status == nameof(StatementImportStatus.Queued)
                ? Accepted(location, result)
                : Created(location, result);
        }
        catch (KeyNotFoundException ex)
        {
            return this.ApiNotFound(ex.Message);
        }
        catch (StatementImportConflictException ex)
        {
            return this.ApiConflict(ex.Message);
        }
        catch (StatementImportValidationException ex)
        {
            return this.ApiBadRequest(ex.Message, ex.Errors);
        }
        catch (InvalidStatementFileException ex)
        {
            return this.ApiBadRequest(ex.Message);
        }
        catch (ImageNormalizationException ex)
        {
            return this.ApiBadRequest(ex.Message);
        }
        catch (InvalidSpreadsheetException ex)
        {
            return this.ApiBadRequest(ex.Message);
        }
        catch (ImageProcessingUnavailableException ex)
        {
            return this.ApiError(StatusCodes.Status503ServiceUnavailable, ex.Message);
        }
    }

    [HttpGet("accounts")]
    public async Task<IActionResult> GetAccounts()
    {
        var result = await _service.GetAccountsAsync(HttpContext.GetUserId());
        return Ok(result);
    }

    [HttpGet]
    public async Task<IActionResult> GetRecent()
    {
        var result = await _service.GetRecentAsync(HttpContext.GetUserId());
        return Ok(result);
    }

    [HttpGet("{id}")]
    public async Task<IActionResult> GetById(string id)
    {
        try
        {
            var result = await _service.GetByIdAsync(HttpContext.GetUserId(), id);
            return Ok(result);
        }
        catch (KeyNotFoundException ex)
        {
            return this.ApiNotFound(ex.Message);
        }
    }

    [HttpPost("{id}/confirm")]
    public async Task<IActionResult> Confirm(string id, [FromBody] ConfirmStatementImportRequestDto request)
    {
        var validation = await _confirmValidator.ValidateAsync(request);
        if (!validation.IsValid)
            return this.ApiValidationError(validation.Errors, "Confirmação inválida.");

        try
        {
            var result = await _service.ConfirmAsync(HttpContext.GetUserId(), id, request);
            return Ok(result);
        }
        catch (KeyNotFoundException ex)
        {
            return this.ApiNotFound(ex.Message);
        }
        catch (StatementImportConflictException ex)
        {
            return this.ApiConflict(ex.Message);
        }
        catch (StatementImportValidationException ex)
        {
            return this.ApiBadRequest(ex.Message, ex.Errors);
        }
    }

    [HttpDelete("{id}")]
    public async Task<IActionResult> Discard(string id)
    {
        try
        {
            await _service.DiscardAsync(HttpContext.GetUserId(), id);
            return NoContent();
        }
        catch (KeyNotFoundException ex)
        {
            return this.ApiNotFound(ex.Message);
        }
        catch (StatementImportConflictException ex)
        {
            return this.ApiConflict(ex.Message);
        }
    }
}
