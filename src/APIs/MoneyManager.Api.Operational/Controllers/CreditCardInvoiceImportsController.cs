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
/// Importação de fatura fechada de cartão: upload (PDF, imagens e planilha processados por IA em segundo plano
/// pelo Worker; OFX lido na hora, sem IA), acompanhamento, cartões elegíveis, confirmação e descarte.
/// </summary>
[ApiController]
[Route("api/credit-card-invoice-imports")]
[Authorize]
public class CreditCardInvoiceImportsController : ControllerBase
{
    private readonly ICreditCardInvoiceImportService _service;
    private readonly IValidator<CreateInvoiceImportRequestDto> _validator;
    private readonly IValidator<ConfirmInvoiceImportRequestDto> _confirmValidator;

    public CreditCardInvoiceImportsController(
        ICreditCardInvoiceImportService service,
        IValidator<CreateInvoiceImportRequestDto> validator,
        IValidator<ConfirmInvoiceImportRequestDto> confirmValidator)
    {
        _service = service;
        _validator = validator;
        _confirmValidator = confirmValidator;
    }

    [HttpPost]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(CreateInvoiceImportValidator.MaxRequestBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = CreateInvoiceImportValidator.MaxRequestBytes)]
    public async Task<IActionResult> Create([FromForm] string? creditCardId, List<IFormFile>? files)
    {
        var request = new CreateInvoiceImportRequestDto { CreditCardId = creditCardId ?? string.Empty };
        foreach (var file in files ?? [])
        {
            using var ms = new MemoryStream();
            await file.CopyToAsync(ms);
            request.Files.Add(new InvoiceImportUploadFileRequestDto
            {
                FileName = file.FileName,
                ContentType = file.ContentType ?? string.Empty,
                Content = ms.ToArray()
            });
        }

        var validation = await _validator.ValidateAsync(request);
        if (!validation.IsValid)
            return this.ApiValidationError(validation.Errors, "Arquivos da fatura inválidos.");

        try
        {
            var result = await _service.CreateAsync(HttpContext.GetUserId(), request);
            var location = $"/api/credit-card-invoice-imports/{result.Id}";

            // Na fila do Worker (PDF, imagens e planilha): aceito, ainda sem revisão; OFX já nasce em revisão
            return result.Status == nameof(InvoiceImportStatus.Queued)
                ? Accepted(location, result)
                : Created(location, result);
        }
        catch (KeyNotFoundException ex)
        {
            return this.ApiNotFound(ex.Message);
        }
        catch (InvoiceImportConflictException ex)
        {
            return this.ApiConflict(ex.Message);
        }
        catch (InvalidInvoiceFileException ex)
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

    [HttpGet("eligible-cards")]
    public async Task<IActionResult> GetEligibleCards()
    {
        var result = await _service.GetEligibleCardsAsync(HttpContext.GetUserId());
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
    public async Task<IActionResult> Confirm(string id, [FromBody] ConfirmInvoiceImportRequestDto request)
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
        catch (InvoiceImportConflictException ex)
        {
            return this.ApiConflict(ex.Message);
        }
        catch (InvoiceImportValidationException ex)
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
        catch (InvoiceImportConflictException ex)
        {
            return this.ApiConflict(ex.Message);
        }
    }
}
