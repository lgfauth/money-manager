# .NET Developer Guide — MoneyManager

## 1. Repository Overview

The .NET solution (`MoneyManager.sln`) is organized into four project groups under `src/`:

| Project | Type | Role |
|---|---|---|
| `src/APIs/MoneyManager.Api.Operational` | ASP.NET Core Web API (.NET 10) | Main user-facing API; handles auth, transactions, budgets, accounts, credit cards, reports, AI receipt analysis |
| `src/APIs/MoneyManager.Api.Backoffice` | ASP.NET Core Web API (.NET 10) | Internal admin API; serves the observability portal (jobs, audit, financial maintenance, legal documents) |
| `src/Supports/MoneyManager.Domain` | Class Library (.NET 10) | Entities, enums, domain exceptions, seeds, repository and unit-of-work interfaces. Only depends on `MongoDB.Bson` (mapping attributes) and `FluentValidation` |
| `src/Supports/MoneyManager.Application` | Class Library (.NET 10) | Application services, DTOs, FluentValidation validators |
| `src/Supports/MoneyManager.Infrastructure` | Class Library (.NET 10) | MongoDB context, migrations and repositories, JWT token service, AES encryption, AI receipt analysis, Banco MCP (Open Finance) client, EfiBank payment gateway, process log store, worker command queue |
| `src/Supports/MoneyManager.Observability` | Class Library (.NET 10) | Structured process logging (`IProcessLogger`, `ProcessLogger`, `IProcessLogStore`) |
| `src/Workers/MoneyManager.Worker.Operational` | .NET Generic Host Worker (.NET 10) | Background jobs: recurring transactions, daily reminders, credit-card invoice status, financial-health snapshots, bank sync (Open Finance), subscription expiration, e-mail outbox |
| `tests/MoneyManager.Tests` | xUnit Test Project (.NET 10) | Unit tests covering Application services, Presentation controllers and Worker processors and options |
| `tests/MoneyManager.Assistant.Evals` | Console (.NET 10), not a test project | Assistant evaluation: 34 cases in `cases.json` run against the real `AssistantService` on a seeded `MoneyManagerEvals` database; not run by `dotnet test` (paid API). See `docs/PROJECT_SETUP.md` |

---

## 2. Architecture

### 2.1 Architectural Pattern

The solution follows **Clean Architecture** with four explicit layers. Each layer depends only on layers below it:

```
Presentation (API / Worker)
        ↓
   Application
        ↓
     Domain
        ↑
  Infrastructure  ←  injects implementations, referenced only by DI root (Program.cs)
```

There is **no CQRS, no MediatR, no AutoMapper** in this codebase.

### 2.2 Layer Responsibilities

| Layer / Project | What belongs here | Examples |
|---|---|---|
| **Domain** `MoneyManager.Domain` | Entities, enums, domain exceptions, repository interfaces, unit-of-work interface | `Transaction`, `User`, `Category`, `IRepository<T>`, `IUnitOfWork`, `ConcurrencyException` |
| **Application** `MoneyManager.Application` | Service interfaces, service implementations, request/response DTOs, FluentValidation validators | `TransactionService`, `ITransactionService`, `CreateTransactionRequestDto`, `TransactionResponseDto`, `CreateTransactionValidator` |
| **Infrastructure** `MoneyManager.Infrastructure` | Concrete repository implementations, MongoDB context, security (JWT), AI integration, observability store | `Repository<T>`, `TransactionRepository`, `UnitOfWork`, `MongoContext`, `TokenService`, `AnthropicReceiptAnalysisService` |
| **Presentation** `MoneyManager.Api.Operational` | Thin controllers, middleware pipeline, error extensions, HttpContext helpers | `TransactionsController`, `ExceptionHandlingMiddleware`, `ControllerBaseErrorExtensions`, `HttpContextExtensions` |
| **Observability** `MoneyManager.Observability` | Structured process logger interfaces and implementations | `IProcessLogger`, `ProcessLogger`, `IProcessLogStore`, `ProcessLogDocument` |

> **Note**: Service interfaces (`ITransactionService`, etc.) are co-located with their implementations inside `MoneyManager.Application/Services/` in the same file. This is the established convention — do not move interfaces to separate files unless explicitly asked.

### 2.3 Dependency Rules

- `Domain` → no references to any other project; only the `MongoDB.Bson` and `FluentValidation` NuGet packages
- `Application` → references `Domain` and `Observability`
- `Infrastructure` → references `Domain`, `Application`, and `Observability`
- `MoneyManager.Api.Operational` (Presentation) → references `Application`, `Infrastructure`, `Observability`, `Domain`
- `MoneyManager.Worker.Operational` → references `Application`, `Infrastructure`, `Observability`, `Domain`
- **Infrastructure is never referenced by Application or Domain** — only by Presentation and Workers via DI

### 2.4 CQRS Pattern

Not applicable — not used in this codebase.

### 2.5 Result / Error Handling Pattern

This codebase uses **exception-based error signaling**, not a Union/Result type. Specific exception types map to HTTP status codes through `ExceptionHandlingMiddleware`:

```csharp
private static int DetermineStatusCode(Exception exception) => exception switch
{
    KeyNotFoundException        => StatusCodes.Status404NotFound,
    InvalidOperationException   => StatusCodes.Status400BadRequest,
    BankMcpKeyExpiredException  => StatusCodes.Status422UnprocessableEntity, // 401 é só para a sessão: o frontend desloga
    UnauthorizedAccessException => StatusCodes.Status401Unauthorized,
    ConcurrencyException        => StatusCodes.Status409Conflict,
    InvoiceImportConflictException => StatusCodes.Status409Conflict,
    StatementImportConflictException => StatusCodes.Status409Conflict,
    ImageProcessingUnavailableException => StatusCodes.Status503ServiceUnavailable,
    PremiumRequiredException    => StatusCodes.Status403Forbidden,
    AssistantUnavailableException => StatusCodes.Status503ServiceUnavailable,
    AssistantCostCapReachedException => StatusCodes.Status503ServiceUnavailable,
    AssistantConsentRequiredException => StatusCodes.Status428PreconditionRequired, // distinto do 403 de premium
    AssistantQuotaExceededException => StatusCodes.Status429TooManyRequests,
    AssistantQuestionInProgressException => StatusCodes.Status409Conflict,
    AssistantActionConflictException => StatusCodes.Status409Conflict,
    UserTokenException          => StatusCodes.Status400BadRequest,   // code: token_invalid, token_expired...
    EmailSendLimitException     => StatusCodes.Status429TooManyRequests, // code + retryAfterSeconds + Retry-After
    _                           => StatusCodes.Status500InternalServerError
};
```

Services throw these exceptions; controllers do not need a try/catch for domain errors (the middleware handles them). However, controllers do catch exceptions explicitly in several places for finer-grained responses via the `ControllerBaseErrorExtensions` helpers:

```csharp
// From TransactionsController
catch (KeyNotFoundException)
{
    return this.ApiNotFound();
}
catch (Exception ex)
{
    return this.ApiBadRequest(ex.Message);
}
```

All error responses are shaped by `ApiErrorResponseFactory` into `ApiErrorResponse`:

```csharp
// MoneyManager.Api.Operational/Models/ApiErrorResponse.cs
public sealed class ApiErrorResponse
{
    public int StatusCode { get; init; }
    public string Message { get; init; } = string.Empty;
    public List<string> Errors { get; init; } = [];
    public string TraceId { get; init; } = string.Empty;
    public string Path { get; init; } = string.Empty;
    public DateTime TimestampUtc { get; init; } = DateTime.UtcNow;
    public string? Details { get; init; }  // only in Development
    public string? Code { get; init; }     // stable reason for the frontend (e.g. "token_expired"); null otherwise
    public int? RetryAfterSeconds { get; init; } // wait time on limit errors (429); null otherwise
}
```

When the frontend must tell reasons apart for the same status, give the exception a stable code and
map it in `ExceptionHandlingMiddleware.HandleExceptionAsync` (it calls
`ApiErrorResponseFactory.CreateWithCode`), as `UserTokenException.Code` and
`EmailSendLimitException` do. Codes are snake_case English constants on the exception class.

---

## 3. How to Build New Features

### 3.1 Adding a New API Endpoint

> The `SavingsGoal` examples are hypothetical and do not exist in the codebase.
> Before using them, define the entity, repository contract and implementation,
> add `SavingsGoals` to `IUnitOfWork` and `UnitOfWork`, and include persisted user
> data in the account-deletion flow. See `TransactionService` and
> `TransactionsController` for real implementations.

**Step 1 — Define the Request DTO** in `MoneyManager.Application/DTOs/Request/`:

```csharp
// MoneyManager.Application/DTOs/Request/CreateSavingsGoalRequestDto.cs
namespace MoneyManager.Application.DTOs.Request;

public class CreateSavingsGoalRequestDto
{
    public string CategoryId { get; set; } = string.Empty;
    public decimal Limit { get; set; }
    public int Year { get; set; }
    public int Month { get; set; }
}
```

**Step 2 — Define the Response DTO** in `MoneyManager.Application/DTOs/Response/`:

```csharp
// MoneyManager.Application/DTOs/Response/SavingsGoalResponseDto.cs
namespace MoneyManager.Application.DTOs.Response;

public class SavingsGoalResponseDto
{
    public string Id { get; set; } = string.Empty;
    public string CategoryId { get; set; } = string.Empty;
    public decimal Limit { get; set; }
    public int Year { get; set; }
    public int Month { get; set; }
}
```

**Step 3 — Add the Validator** in `MoneyManager.Application/Validators/`:

```csharp
// MoneyManager.Application/Validators/CreateSavingsGoalValidator.cs
using FluentValidation;
using MoneyManager.Application.DTOs.Request;

namespace MoneyManager.Application.Validators;

public class CreateSavingsGoalValidator : AbstractValidator<CreateSavingsGoalRequestDto>
{
    public CreateSavingsGoalValidator()
    {
        RuleFor(x => x.CategoryId).NotEmpty().WithMessage("Category ID is required");
        RuleFor(x => x.Limit).GreaterThan(0).WithMessage("Limit must be greater than 0");
        RuleFor(x => x.Month).InclusiveBetween(1, 12).WithMessage("Month must be between 1 and 12");
    }
}
```

**Step 4 — Add the Service** in `MoneyManager.Application/Services/`. Interface and implementation go in the same file:

```csharp
// MoneyManager.Application/Services/SavingsGoalService.cs
using MoneyManager.Application.DTOs.Request;
using MoneyManager.Application.DTOs.Response;
using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Interfaces;

namespace MoneyManager.Application.Services;

public interface ISavingsGoalService
{
    Task<SavingsGoalResponseDto> CreateAsync(string userId, CreateSavingsGoalRequestDto request);
}

public class SavingsGoalService : ISavingsGoalService
{
    private readonly IUnitOfWork _unitOfWork;

    public SavingsGoalService(IUnitOfWork unitOfWork)
    {
        _unitOfWork = unitOfWork;
    }

    public async Task<SavingsGoalResponseDto> CreateAsync(string userId, CreateSavingsGoalRequestDto request)
    {
        var goal = new SavingsGoal
        {
            UserId = userId,
            CategoryId = request.CategoryId,
            Limit = request.Limit,
            Year = request.Year,
            Month = request.Month
        };

        await _unitOfWork.SavingsGoals.AddAsync(goal);
        await _unitOfWork.SaveChangesAsync();

        return MapToDto(goal);
    }

    private static SavingsGoalResponseDto MapToDto(SavingsGoal g) => new()
    {
        Id = g.Id,
        CategoryId = g.CategoryId,
        Limit = g.Limit,
        Year = g.Year,
        Month = g.Month
    };
}
```

**Step 5 — Add the Controller** in `MoneyManager.Api.Operational/Controllers/`:

```csharp
// MoneyManager.Api.Operational/Controllers/SavingsGoalsController.cs
using FluentValidation;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MoneyManager.Application.DTOs.Request;
using MoneyManager.Application.Services;
using MoneyManager.Presentation.Extensions;

namespace MoneyManager.Presentation.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize]
public class SavingsGoalsController : ControllerBase
{
    private readonly ISavingsGoalService _savingsGoalService;
    private readonly IValidator<CreateSavingsGoalRequestDto> _validator;
    private readonly ILogger<SavingsGoalsController> _logger;

    public SavingsGoalsController(
        ISavingsGoalService savingsGoalService,
        IValidator<CreateSavingsGoalRequestDto> validator,
        ILogger<SavingsGoalsController> logger)
    {
        _savingsGoalService = savingsGoalService;
        _validator = validator;
        _logger = logger;
    }

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] CreateSavingsGoalRequestDto request)
    {
        var userId = HttpContext.GetUserId();

        var validation = await _validator.ValidateAsync(request);
        if (!validation.IsValid)
            return this.ApiValidationError(validation.Errors);

        var result = await _savingsGoalService.CreateAsync(userId, request);
        _logger.LogInformation("Meta {SavingsGoalId} criada para o usuário {UserId}", result.Id, userId);
        return StatusCode(StatusCodes.Status201Created, result);
    }
}
```

The example has no GET endpoint, so it returns 201 without a `Location` header.
If a GET-by-ID action is implemented, use `CreatedAtAction` to reference it. 
Let service exceptions reach the middleware rather than converting every failure to 400.

**Deliberate exception — best-effort recording:** `UserPresenceService` (login presence) catches every exception, logs a warning with only the user ID and the exception type, and returns normally, because a failure to record presence must never block login, registration or session renewal. Use this only for side records that must not affect the main flow, and document the choice in the service's XML comment.

For file uploads (`multipart/form-data`), declare `IFormFile` / `List<IFormFile>` parameters **without**
`[FromForm]`: `[ApiController]` already binds them from the form, and Swashbuckle (6.3+) fails to
generate the Swagger document when `[FromForm]` is applied to an `IFormFile`. Plain form fields
keep `[FromForm]` (e.g. `Create([FromForm] string? accountId, List<IFormFile>? files)` in
`AccountStatementImportsController`).

**Step 6 — Register in `Program.cs`**:

```csharp
// In Program.cs — follow the existing registration block
builder.Services.AddScoped<ISavingsGoalService, SavingsGoalService>();
// Validators are auto-registered:
// builder.Services.AddValidatorsFromAssembly(typeof(RegisterRequestValidator).Assembly);
// No need to register individual validators manually.
```

### 3.2 Integrating an External API

Calls to Anthropic (Claude) use the official SDK — see **Calling Anthropic (Claude)** below. Every
other integration (e.g. `BankMcpClient`, `EfiBankPaymentGateway`) uses `IHttpClientFactory` with a
named client:

**Step 1 — Register the named `HttpClient` in `Program.cs`**:

```csharp
builder.Services.AddHttpClient("myExternalService");
```

**Step 2 — Create the service class** in `MoneyManager.Infrastructure/Services/`:

```csharp
// MoneyManager.Infrastructure/Services/MyExternalService.cs
using System.Net.Http.Json;
using MoneyManager.Application.Services;

namespace MoneyManager.Infrastructure.Services;

public class MyExternalService : IMyExternalService
{
    private readonly HttpClient _httpClient;
    private readonly string _apiKey;

    public MyExternalService(IHttpClientFactory httpClientFactory, IConfiguration configuration)
    {
        _httpClient = httpClientFactory.CreateClient("myExternalService");
        _apiKey = configuration["MyService:ApiKey"] ?? string.Empty;
    }

    public async Task<MyResponseDto> CallAsync(string input)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "https://api.example.com/endpoint");
        request.Headers.Add("x-api-key", _apiKey);
        request.Content = JsonContent.Create(new { input });

        var response = await _httpClient.SendAsync(request);
        response.EnsureSuccessStatusCode();

        return await response.Content.ReadFromJsonAsync<MyResponseDto>()
            ?? throw new InvalidOperationException("Empty response from external service");
    }
}
```

**Step 3 — Register in `Program.cs`**:

```csharp
builder.Services.AddScoped<IMyExternalService, MyExternalService>();
```

**Step 4 — Add the configuration key to `appsettings.json`**:

```json
"MyService": {
  "ApiKey": ""
}
```

**Calling Anthropic (Claude)** — use the official SDK (NuGet `Anthropic`, only in
`MoneyManager.Infrastructure`); never build HTTP requests, headers or the API URL by hand. The client
is registered in one place, `AddAnthropicClient(timeout)`
(`Services/AI/AnthropicServiceCollectionExtensions.cs`), called by the API (`Program.cs`, 100 s) and
by the Worker (`ApplicationServicesExtensions.cs`, 10 min). It registers the named `HttpClient`
`"anthropic"`, `AnthropicSettings` (key from `Anthropic:ApiKey` without the placeholder, model from
`Anthropic:Model`, `IsConfigured`) and a scoped `IAnthropicClient` with automatic retries disabled
and the key always explicit (the SDK never falls back to `ANTHROPIC_API_KEY` or a local profile).
Inject both into the service and check `IsConfigured` before calling. Example from
`AnthropicReceiptAnalysisService`:

```csharp
public AnthropicReceiptAnalysisService(IAnthropicClient client, AnthropicSettings settings) { ... }

var message = await _client.Messages.Create(new MessageCreateParams
{
    Model = _settings.Model,
    MaxTokens = 1024,
    Thinking = new ThinkingConfigDisabled(),
    Messages = [new UserMessageParam { Content = new List<ContentBlockParam>
    {
        new ImageBlockParam { Source = new Base64ImageSource { Data = fileBase64, MediaType = mimeType } },
        new TextBlockParam { Text = prompt }
    } }]
});
var text = string.Concat(message.Content.Select(b => b.Value).OfType<TextBlock>().Select(b => b.Text));
```

Map the SDK's typed exceptions (`Anthropic.Exceptions`) to the project's exceptions:
`AnthropicApiException` (HTTP status from the API, with `StatusCode` and `ApiMessage`),
`AnthropicInvalidDataException` (unreadable response) and anything else (network, timeout). Tests
build the client with `AnthropicServiceCollectionExtensions.CreateClient(new HttpClient(stubHandler), ...)`
and assert on the JSON body captured by the stub handler.

**Long calls and retries (worker jobs)** — when the call can produce a large response or run for
minutes, follow `AnthropicInvoiceDocumentAnalysisService`: stream with
`client.Messages.CreateStreaming(...)` (the SDK sets `stream: true`), read only the text deltas of
`text` blocks, take the stop reason from `message_delta` and require the `message_stop` event — the
SDK ends the enumeration without an error when the connection drops early, so the service treats a
missing `message_stop` as a transient failure. Bound the whole call with a linked
`CancellationTokenSource`, and classify failures with a domain exception that carries `IsTransient`
(`InvoiceDocumentAnalysisException`):

| SDK exception | Meaning | Classification |
|---|---|---|
| `AnthropicApiException` (`StatusCode`) | error status from the API | 408/429/5xx/529 transient, other 4xx definitive |
| `AnthropicSseException` (`Type`) | error event in the middle of the stream | `overloaded_error`, `api_error`, `rate_limit_error`, `timeout_error` transient, others definitive |
| `AnthropicInvalidDataException` | unreadable stream event | transient |
| `AnthropicIOException`, `HttpRequestException`, `IOException`, timeout | network | transient |

Cancellation requested by the caller is rethrown as cancellation. Never log the document content,
base64, extracted personal data or the SDK exception messages; the domain exception carries only the
friendly message. A service used only by the Worker is registered in
`WorkerHost/DependencyInjection/ApplicationServicesExtensions.cs`, not in the API `Program.cs`.

### 3.3 Database Access

All database access goes through `IUnitOfWork`. For simple entities, the generic `Repository<T>` is sufficient. For queries beyond what the base repository provides, create a specialized repository.

**Adding a simple query to an existing repository** — inherit from `Repository<T>` and override or add methods:

```csharp
// MoneyManager.Infrastructure/Repositories/SavingsGoalRepository.cs
using MongoDB.Driver;
using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Interfaces;
using MoneyManager.Infrastructure.Data;

namespace MoneyManager.Infrastructure.Repositories;

public class SavingsGoalRepository : Repository<SavingsGoal>, ISavingsGoalRepository
{
    public SavingsGoalRepository(MongoContext context) : base(context, "savings_goals") { }

    public async Task<IEnumerable<SavingsGoal>> GetByUserAndMonthAsync(string userId, int year, int month)
    {
        var filter = Builders<SavingsGoal>.Filter.And(
            Builders<SavingsGoal>.Filter.Eq(g => g.UserId, userId),
            Builders<SavingsGoal>.Filter.Eq(g => g.Year, year),
            Builders<SavingsGoal>.Filter.Eq(g => g.Month, month),
            Builders<SavingsGoal>.Filter.Eq(g => g.IsDeleted, false)
        );

        return await Collection.Find(filter).ToListAsync();
    }
}
```

**Filter by `UserId` and `IsDeleted = false`** in user-scoped queries. The existing
generic `GetByIdAsync` filters only by ID; services using it must check ownership
and deletion status before using the result.

The `UnitOfWork` uses **lazy initialization** — add new repositories there:

```csharp
// In UnitOfWork.cs
private ISavingsGoalRepository? _savingsGoalRepository;
public ISavingsGoalRepository SavingsGoals => _savingsGoalRepository ??= new SavingsGoalRepository(_context);
```

`SaveChangesAsync` currently does nothing: repository operations execute immediately,
and `IUnitOfWork` does not automatically make changes across collections atomic.

### 3.4 Adding a New Worker or Job

Workers are `BackgroundService` implementations hosted in `MoneyManager.Worker.Operational`. The pattern is: one `*Worker.cs` (the `BackgroundService` loop) + one `*Processor.cs` (the actual business logic).

**Step 1 — Create the Processor**:

```csharp
// MoneyManager.Worker.Operational/WorkerHost/Services/MyJobProcessor.cs
using MoneyManager.Application.Services;
using MoneyManager.Observability;

namespace TransactionSchedulerWorker.WorkerHost.Services;

internal sealed class MyJobProcessor(
    IProcessLogger processLogger,
    IMyService myService) 
{
    public async Task ProcessAsync(CancellationToken cancellationToken)
    {
        processLogger.AddStep("Iniciando processamento do job");

        await myService.DoWorkAsync();

        processLogger.AddStep("Processamento finalizado");
    }
}
```

**Step 2 — Create the Worker** by following `ScheduledTransactionWorker` or
`SubscriptionExpirationWorker` for scheduling, time zones, cancellation and backoffice
commands. The loop must execute the processor only when a scheduled run is due
or an allowed `run-now` command is claimed, not on every polling iteration.

For each execution, the worker creates a scope, starts its scoped `IProcessLogger`,
calls the processor, and finishes the log, including on failure. `AddStep` requires
`Start` first. The following is the execution portion only, not a scheduling loop;
the worker receives `IServiceScopeFactory scopeFactory` through constructor injection:

```csharp
private async Task RunOnceAsync(CancellationToken cancellationToken)
{
    await using var scope = scopeFactory.CreateAsyncScope();
    var processLogger = scope.ServiceProvider.GetRequiredService<IProcessLogger>();
    var processor = scope.ServiceProvider.GetRequiredService<MyJobProcessor>();
    processLogger.Start("MyJob");

    try
    {
        await processor.ProcessAsync(cancellationToken);
        processLogger.Finish(success: true);
    }
    catch (Exception ex)
    {
        processLogger.Finish(success: false, exception: ex);
        throw;
    }
}
```

**Step 3 — Register in `ServiceCollectionExtensions.cs`**:

```csharp
services.AddScoped<MyJobProcessor>();
services.AddHostedService<MyJobWorker>();
```

**Step 4 — Add schedule options**: each worker has its own `*ScheduleOptions` class in `WorkerHost/Options/` with a `SectionName` constant (e.g. `SubscriptionExpirationScheduleOptions`), bound in `ServiceCollectionExtensions` with `.ValidateOnStart()`, plus the matching section in the Worker's `appsettings.json`. `ValidateOnStart` alone does not enforce `[Range]` attributes; when a wrong value would change who is affected, validate explicitly (`.Validate(...)` or an `IValidateOptions<T>` such as `InactivityNoticeScheduleOptionsValidation`) so the Worker refuses to start with a clear message.

> Real workers receive `WorkerCommandQueueService` to honour backoffice commands.
> The worker starts and finishes the process log around the processor call so the
> execution appears in `worker_process_logs`.

**Daily jobs and schedule changes**: the older daily workers (e.g. `AssistantRetentionWorker`)
run as soon as the schedule is changed in the Backoffice, because the computed due slot no
longer matches the one stored at startup. A job with external effects must not do that:
`InactivityNoticeWorker` uses `DailyRunTracker`, which takes the latest due slot as the new
baseline (without running) at startup and on every hour/minute/time-zone change, and runs only
when a new slot of the same schedule comes due.

**Testing a worker**: `tests/MoneyManager.Tests` references the Worker project, and the Worker
exposes its internal types to it (`InternalsVisibleTo` in the `.csproj`). Test the processor with
substitutes (`IProcessLogger`, the Application service, `ITimeProvider`), the options validation
(including the real registration through `AddWorkerHost` with in-memory configuration) and pure
scheduling helpers. Tests live in `tests/MoneyManager.Tests/Worker/`. The loop itself depends on
`WorkerCommandQueueService` (MongoDB) and is checked manually with `run-now`.

### 3.4.1 Sending E-mail (Outbox Queue)

APIs never talk to the e-mail provider. A feature that sends e-mail writes an item to the
`email_outbox` queue, and the `EmailOutboxWorker` sends it (`EmailOutboxProcessingService`, with
the atomic claim of `EmailOutboxRepository.ClaimNextDueAsync`, growing retry delays and the
definitive failure after `EmailOutbox:MaxAttempts`).

```csharp
// In an Application service (inject IEmailOutboxService)
await _emailOutboxService.EnqueueAsync(
    EmailType.PasswordChanged,
    user.Id,
    user.Email,
    new Dictionary<string, string>
    {
        [EmailTemplateCatalog.Name] = user.Name,
        [EmailTemplateCatalog.Email] = user.Email,
    });
```

- Only the placeholders allowed for the type are stored; values are HTML-escaped when the Worker
  renders the e-mail (`EmailRenderer`), so pass plain text, never HTML.
- A new kind of e-mail needs a value in `EmailType` and a definition in `EmailTemplateCatalog`
  (allowed and required placeholders, default subject and body in Markdown, HTML and text, and
  sample values). The catalog tests check that the defaults use only allowed placeholders and
  contain the required ones. The Backoffice seeder then creates its row in `email_templates` and
  the admin can edit it; the validator and the Backoffice page read the placeholders from the
  catalog, so nothing else changes (only the `EmailType` union in the Backoffice
  `src/types/email-template.ts`). Placeholder names are case-insensitive: the queue stores them in
  lowercase and `EmailRenderer` looks them up ignoring case, so a camelCase name such as
  `diasSemAcesso` works in the catalog, the templates and the sample values.
- Extra e-mail headers (e.g. `List-Unsubscribe` of the inactivity reminder, built by
  `InactivityReminderOptOutService.BuildUnsubscribeHeaders`) go through the `EnqueueAsync`
  overload with `headers`. Header names accept letters, digits and hyphens and values cannot have
  line breaks (`ArgumentException`). They may carry a token, so they are erased with the
  placeholders after sending, `ResendEmailSender` sends them in the `headers` field and
  `LogEmailSender` logs only their names.
- The Worker renders with the template stored in `email_templates` (edited in the Backoffice),
  falling back to the catalog default (`EmailTemplateCatalog.ContentOrDefault`). Only the
  Backoffice API converts Markdown (Markdig, in `EmailTemplateMarkdownConverter`); the Application
  and the Worker only replace placeholders in the stored HTML and text.
- The provider is `IEmailSender` (`LogEmailSender` or `ResendEmailSender`, chosen by
  `Email:Provider` in `AddEmailSender`). It returns `EmailSendResult` (sent, transient or
  permanent failure) instead of throwing; the processor decides whether to retry.
- Placeholder values (which may hold a link with a token) are erased from the item after it is
  sent or definitively fails, and items expire 30 days after creation (TTL index).
- Never log the recipient address, the token, the subject or the body: logs and process steps carry
  only the e-mail type, the outbox item id and the user id.

### 3.4.2 One-Time Tokens in E-mail Links

Links that prove ownership of an e-mail address (confirmation, password reset) use
`IUserTokenService` and the `user_tokens` collection. Never store or log the token itself.

```csharp
// Issue: invalidates the user's previous tokens of the purpose and returns the plain token
var rawToken = await _userTokenService.IssueAsync(
    user.Id, UserTokenPurpose.EmailConfirmation, user.Email, TimeSpan.FromDays(7));
// ...build the link with it and enqueue the e-mail (section 3.4.1)

// Use: find by hash, check the owner, then consume atomically
var token = await _userTokenService.FindAsync(request.Token, UserTokenPurpose.EmailConfirmation)
    ?? throw UserTokenException.Invalid();
// ...load the user; refuse with UserTokenException.EmailMismatch() if token.Email is not the account e-mail
await _userTokenService.ConsumeAsync(token); // throws Used / Invalid / Expired
```

- The token is 32 random bytes in Base64Url; the database keeps only its SHA-256
  (`UserTokenService.Hash`, unique index on `tokenHash`).
- Consumption is a conditional update (`TryConsumeAsync`: not used, not invalidated, not expired),
  so two requests with the same link never both succeed.
- Invalidation sets `InvalidatedAt` and keeps the document; the TTL index removes tokens 7 days
  after `expiresAt`, so an old link is still reported as expired instead of invalid.
- A link that may be used many times (the inactivity reminder opt-out,
  `UserTokenPurpose.InactivityReminderOptOut`) uses `IssueReusableAsync`, which does not invalidate
  older tokens, and `ValidateReusableAsync`, which throws `Invalid`/`Expired` but never marks the
  token as used.
- A token in a URL query string (`?token=…`) is masked as `***` by
  `RequestLoggingMiddleware.SanitizeQueryString` (keys in `SensitiveQueryKeys`), and the NLog rules of
  the Operational API drop the `Information` logs of `Microsoft.AspNetCore.Hosting.Diagnostics` and
  `RedirectResultExecutor`, which would write the full URL. A new sensitive query parameter goes into
  `SensitiveQueryKeys`.
- User-requested sends are rate limited by `EmailSendLimits.GetRetryAfter` over the user's
  `email_outbox` items of the same type; refuse with `EmailSendLimitException(retryAfter)`.
- Endpoints that take an e-mail address without a session (password reset request) must not reveal
  whether the account exists: same response, same status and a minimum response time
  (`PasswordResetService.RequestAsync` pads with `Task.Delay(remaining, timeProvider)`), and the
  rate limit is logged instead of returned.
- Anything that confirms the e-mail or gives a new confirmation deadline (confirmation link,
  e-mail change, password reset) must call `IEmailConfirmationEnforcementService.Forget(userId)`,
  so a user blocked for an unconfirmed e-mail is released on the next request (the block state is
  cached for 60 s per user).

**Blocked users and new endpoints.** With `EmailConfirmation:EnforceAfterDeadline` on,
`EmailConfirmationEnforcementMiddleware` (after `UseAuthentication`) answers `403` with `code`
`email_not_confirmed` to every authenticated request to an `[Authorize]` endpoint from a user past
the confirmation deadline. Anonymous endpoints pass. A new endpoint needed to get out of that state
(session, resend/confirm, e-mail change, account deletion) gets `[AllowUnconfirmedEmail]`
(`Middlewares/AllowUnconfirmedEmailAttribute.cs`) and must be added to the list checked by
`EmailConfirmationEnforcementMiddlewareTests.AllowUnconfirmedEmail_ShouldBeOnlyOnTheExceptionRoutes`;
any other endpoint needs nothing.

### 3.5 Adding a New Domain Entity

```csharp
// MoneyManager.Domain/Entities/MyEntity.cs
using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace MoneyManager.Domain.Entities;

[BsonIgnoreExtraElements]
public class MyEntity
{
    [BsonId]
    [BsonRepresentation(BsonType.ObjectId)]
    public string Id { get; set; } = ObjectId.GenerateNewId().ToString();

    [BsonElement("userId")]
    public string UserId { get; set; } = string.Empty;

    [BsonElement("name")]
    public string Name { get; set; } = string.Empty;

    [BsonElement("isDeleted")]
    public bool IsDeleted { get; set; }

    [BsonElement("createdAt")]
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    [BsonElement("updatedAt")]
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}
```

Rules:
- Every entity that belongs to a user must have `UserId`
- Every entity must have `IsDeleted` for soft delete
- Use `[BsonElement("camelCase")]` for all fields
- Use `[BsonIgnoreExtraElements]` on the class
- The `Id` must use `[BsonId]` + `[BsonRepresentation(BsonType.ObjectId)]`. Exception: a global single-document configuration (e.g. `AssistantSettings`) uses a fixed string id and its own repository outside `IRepository<T>`
- `decimal` fields that will be summed in a MongoDB aggregation (e.g. `AssistantMessage.CostUsd`) must use `[BsonRepresentation(BsonType.Decimal128)]`: the driver stores `decimal` as a string by default, and `$sum` ignores strings

### 3.6 Adding Validation

Validators live in `MoneyManager.Application/Validators/` and are auto-discovered by the assembly scan in `Program.cs`. Create a class extending `AbstractValidator<TRequest>`:

```csharp
// MoneyManager.Application/Validators/CreateMyEntityValidator.cs
using FluentValidation;
using MoneyManager.Application.DTOs.Request;

namespace MoneyManager.Application.Validators;

public class CreateMyEntityValidator : AbstractValidator<CreateMyEntityRequestDto>
{
    public CreateMyEntityValidator()
    {
        RuleFor(x => x.Name)
            .NotEmpty().WithMessage("Name is required")
            .MaximumLength(100).WithMessage("Name cannot exceed 100 characters");
    }
}
```

New-password rules (length, uppercase, digit, special character) are shared through
`PasswordRules.MustBeStrongPassword()` — used by registration, profile password change and password
reset. Keep `NotEmpty` in each validator with the field's own message:

```csharp
RuleFor(x => x.NewPassword)
    .NotEmpty().WithMessage("Nova senha obrigatória")
    .MustBeStrongPassword();
```

In the controller, invoke the validator explicitly — **do not rely on `[ApiController]` automatic model validation**:

```csharp
var validation = await _validator.ValidateAsync(request);
if (!validation.IsValid)
    return this.ApiValidationError(validation.Errors);
```

### 3.7 Logging and Observability

**Structured logging with `ILogger<T>`** (NLog):

```csharp
_logger.LogInformation("Meta {SavingsGoalId} criada para o usuário {UserId}", result.Id, userId);
_logger.LogWarning("Limite da meta excedido para o usuário {UserId}, categoria {CategoryId}", userId, categoryId);
_logger.LogError(ex, "Erro ao criar meta para o usuário {UserId}", userId);
```

**Process logging with `IProcessLogger`** — use this for multi-step business operations to produce a structured JSON trace:

```csharp
public class SavingsGoalService : ISavingsGoalService
{
    private readonly IProcessLogger _processLogger;

    public async Task<SavingsGoalResponseDto> CreateAsync(string userId, CreateSavingsGoalRequestDto request)
    {
        _processLogger.AddStep("Criando meta", new Dictionary<string, object?>
        {
            ["userId"] = userId,
            ["categoryId"] = request.CategoryId
        });

        // ... business logic ...

        _processLogger.AddStep("Meta criada", new Dictionary<string, object?> { ["goalId"] = goal.Id });
        return MapToDto(goal);
    }
}
```

`IProcessLogger` is scoped — it is started by the outer scope (controller or worker) and finished at the end of the request. For a new service that should produce a process trace, add `IProcessLogger` as a constructor dependency. It is registered via `services.AddProcessLogger()` which is already present in `Program.cs`.

### 3.8 Dependency Injection Registration

All DI registrations are in `Program.cs` for the APIs. Workers use `ServiceCollectionExtensions.AddWorkerHost()`. Register services by following the existing grouping:

```csharp
// Program.cs — add alongside the existing service registrations

// Singletons (stateless, cross-request shared instances)
builder.Services.AddSingleton<IMyStatelessService, MyStatelessService>();

// Scoped (one instance per HTTP request)
builder.Services.AddScoped<IMyService, MyService>();

// Transient (a new instance every time requested — avoid unless necessary)
builder.Services.AddTransient<IMyTransientHelper, MyTransientHelper>();
```

Always register the **interface → concrete type** pair. Never call `new MyService()` inside application code.

### 3.9 Adding an Assistant Tool

The financial assistant (spec 009) answers questions by calling fixed tools. A tool lives in
`MoneyManager.Application/Services/Assistant/Tools/`, one class per tool, and the agent loop
never changes when a tool is added: `ToolRegistry` builds the catalog from every
`IAssistantTool` registered in DI.

1. **Arguments class** in the tool file, with the Portuguese JSON names of the schema
   (`[JsonPropertyName("dataInicio")]`). Dates are `string?` (`AAAA-MM-DD`), so a malformed date
   becomes a validation message instead of a deserialization failure. Period arguments implement
   `IAssistantPeriodArguments`. **Never add `userId`**: the user always comes from
   `ToolContext.UserId` (JWT).
2. **Validator** in `Application/Validators/` (`<Tool>Validator`). Reuse the period rule with
   `Include(new AssistantPeriodArgumentsValidator())` (valid dates, end ≥ start, at most 24
   months) and use the limits in `AssistantToolLimits` (50 items, 10 table rows). Messages are in
   Portuguese and go back to the model, which corrects the call. For a nested period (an object
   such as `periodoA`), use `AssistantPeriodArgument` and prefix each message with the field name,
   as `ComparePeriodsToolValidator` does.
3. **Tool class** extending `AssistantTool<TArgs>`: `Name` (Portuguese, snake_case), `Description`
   (when to use it — it guides the model's choice), `InputSchemaJson` (closed object,
   `additionalProperties: false`), `DefaultStatusLabel`/`GetStatusLabel` (text shown while it
   runs) and `ExecuteAsync`. The base class binds and validates the arguments; malformed or
   invalid arguments become `AssistantToolResult.Error(...)` for the model, never an exception.
4. **Result** with `AssistantToolResult.Success(modelContent, summary, display, source)`:
   - `modelContent`: compact JSON (`AssistantToolJson.Serialize`) with dates, descriptions
     (`AssistantToolFormat.Truncate`), amounts, category, account/card and pre-computed totals —
     never whole Mongo documents, CPF, account numbers or keys;
   - `summary`: short text stored in the message (counts and totals, no payload);
   - `display`: `AssistantDisplayBlock` table, at most `AssistantToolLimits.MaxDisplayRows` rows,
     money as invariant text (`AssistantToolFormat.Money`);
   - `source`: `AssistantDisplaySource` with the item count and the filters the `/transactions`
     page reads from the URL. Leave it `null` when the answer does not come from summed entries
     (`saldo_contas`, `fatura_cartao`, `listar_categorias`).
   Read tools only read: never call a service method that writes as a side effect (e.g.
   `ICreditCardInvoiceService.GetByCardAsync` opens the current invoice), read the repositories
   instead. The only exception is a write tool (next section), which writes just its proposal.
5. **Sums and grouping** use `AssistantLedger`, which applies the Reports page rules through
   `ReportEntryBuilder` (accrual by installment, no own-account transfers, no invoice payments,
   primary currency only) and ends periods today in Brasília, so the assistant returns the same
   numbers as the Reports page. Every query filters by `context.UserId`.
6. **Register** in `Program.cs` of the Operational API:
   `builder.Services.AddScoped<IAssistantTool, MyTool>();` (the validator is picked up by the
   assembly scan).
7. **Tests** in `tests/MoneyManager.Tests/Application/Services/Assistant/`: happy path, invalid
   arguments returning an error result, and user isolation with two users
   (`AssistantToolScenario` simulates repositories that filter by user).
8. **Eval cases** in `tests/MoneyManager.Assistant.Evals/cases.json`. The eval project registers
   every `IAssistantTool` by assembly scan, so the tool is already available there. Expected
   values reference facts computed from the seed (`EvalFacts`), never literal amounts. Run
   `--simulate` to check that the tool returns those values before a paid run.

> Validating tool arguments inside the tool is the one exception to "validation is invoked in
> the controller": the caller is the model, not an HTTP request.

#### Write tools (confirmation required)

A tool that changes user data never writes the change itself. `propor_recategorizacao`
(`ProposeRecategorizationTool`) is the reference:

1. The tool checks ownership and every rule the real write will check (shared in a helper such
   as `AssistantRecategorization`, used by both the tool and the confirmation), then saves only an
   `AssistantPendingAction` with the before/after payload, `Status = Pending` and
   `ExpiresAt = now + AssistantActionService.ActionLifetime`, linked to
   `ToolContext.MessageId`/`ConversationId` (set by the agent loop; refuse when they are missing).
   Before saving, reserve the proposed items in `ToolContext.ProposalBudget`
   (`AssistantProposalBudget`, one per question, limit `Assistant:MaxRecategorizationsPerAnswer`):
   reserve only after every check passes, release on a failed save, and answer `not_allowed` with
   `LimitReachedMessage()` when nothing fits, so the model warns the user what was left out.
2. It returns `AssistantToolResult` with `PendingAction` set. The loop emits the SSE event
   `pending_action` right after `tool_end` and stores a copy of the card in
   `AssistantMessage.ActionProposals`, so the history can still show it after the TTL index
   removes an expired pending proposal. The model content says nothing was changed yet.
3. The change is applied by `AssistantActionService.ConfirmAsync`, outside the LLM loop, through
   the transaction services and never changing amounts: account transactions go through the manual
   edit (`ITransactionService.UpdateAsync`, same data, new category); card purchases go through
   `ICreditCardTransactionService.UpdateCategoryAsync`, which changes only the category of every
   installment, even in closed or paid invoices (the full screen edit still refuses those).
   Re-check everything, reserve the action atomically
   (`TryChangeStatusAsync(Pending → Confirmed)`) **before** writing, roll the reservation back if
   the write fails, and return the stored result on a repeated confirmation (idempotent).
4. Refusals after the proposal (expired, cancelled, data changed) throw
   `AssistantActionConflictException` (`409`) and write nothing.
5. Tests must assert the tool never writes to the target entity.
6. For many changes at once, follow `propor_recategorizacoes` (`ProposeRecategorizationsTool`):
   one call creates one action with `Items`, invalid items stay out with their reason (they do not
   fail the call), installments of the same card purchase collapse into one item (the change
   applies to every installment), and only what fits in the proposal budget is reserved. Its confirmation
   (`ConfirmAsync` with optional `transactionIds`) applies item by item, marks each item
   `Applied`/`Failed`/`NotSelected`, saves after every item (`UpdateItemsAsync`) and never rolls the
   batch back to `Pending`, because part of it may already be written.

---

## 4. Code Conventions

### 4.1 Naming Conventions

| Element | Convention | Example |
|---|---|---|
| Classes | PascalCase | `TransactionService`, `MongoContext` |
| Interfaces | `I` prefix + PascalCase | `ITransactionService`, `IUnitOfWork` |
| Methods | PascalCase | `CreateAsync`, `GetByIdAsync` |
| Properties | PascalCase | `UserId`, `IsDeleted` |
| Parameters / local vars | camelCase | `userId`, `request`, `result` |
| Private fields | `_camelCase` | `_unitOfWork`, `_logger` |
| Constants | PascalCase | `SectionName` |
| Request DTOs | `*RequestDto` | `CreateTransactionRequestDto` |
| Response DTOs | `*ResponseDto` | `TransactionResponseDto` |
| Validators | `*Validator` | `CreateTransactionValidator` |
| Services | `*Service` | `TransactionService` |
| Repositories | `*Repository` | `TransactionRepository` |
| Controllers | `*Controller` | `TransactionsController` |
| Worker classes | `*Worker` | `ScheduledTransactionWorker` |
| Processor classes | `*Processor` | `RecurringTransactionsProcessor` |
| Log messages | **português** | `"Processando recorrências vencidas"` |
| Comments | **português** | `// Valida que a connection string não é o placeholder` |

### 4.2 File and Folder Organization

| File type | Location |
|---|---|
| Domain entities | `MoneyManager.Domain/Entities/` |
| Domain enums | `MoneyManager.Domain/Enums/` |
| Domain exceptions | `MoneyManager.Domain/Exceptions/` |
| Repository interfaces | `MoneyManager.Domain/Interfaces/` |
| Service interface + implementation | `MoneyManager.Application/Services/` (same file) |
| Request DTOs | `MoneyManager.Application/DTOs/Request/` |
| Response DTOs | `MoneyManager.Application/DTOs/Response/` |
| Validators | `MoneyManager.Application/Validators/` |
| Repository implementations | `MoneyManager.Infrastructure/Repositories/` |
| MongoDB context/settings | `MoneyManager.Infrastructure/Data/` |
| External service integrations | `MoneyManager.Infrastructure/Services/` |
| Controllers | `MoneyManager.Api.Operational/Controllers/` |
| Middleware | `MoneyManager.Api.Operational/Middlewares/` |
| Controller extension methods | `MoneyManager.Api.Operational/Extensions/` |

### 4.3 DTO and Mapping Conventions

There is no AutoMapper. Mapping is done with **private static `MapToDto` methods** inside the service class:

```csharp
private static CategoryResponseDto MapToDto(Category c) => new()
{
    Id = c.Id,
    Name = c.Name,
    Type = c.Type,
    Color = c.Color
};
```

For mappings that require async lookups (e.g., resolving account name from id), use `private async Task<TDto> MapToDtoAsync(...)`.

Request and response DTOs are plain classes (not records) with standard `{ get; set; }` properties.

### 4.4 Configuration and Secrets

Configuration keys are read in `Program.cs` or in service constructors via `IConfiguration`:

```csharp
// Constructor injection pattern (from TokenService)
public TokenService(IConfiguration configuration)
{
    var jwtSettings = configuration.GetSection("Jwt");
    _secretKey = jwtSettings["SecretKey"]
        ?? throw new InvalidOperationException("JWT SecretKey não configurada.");
}
```

For strongly-typed options (worker schedules), use the Options pattern:

```csharp
// Registration
services.AddOptions<ScheduleOptions>()
    .Bind(configuration.GetSection(ScheduleOptions.SectionName))
    .ValidateOnStart();

// Consumption
public MyWorker(IOptions<ScheduleOptions> scheduleOptions)
{
    _schedule = scheduleOptions.Value;
}
```

Secrets are **never hardcoded**. In `appsettings.json` they are left as placeholder strings (e.g., `"strong_text_for_secret_here"`). Real values are injected via environment variables in production (Railway convention: `Jwt__SecretKey` maps to `Jwt:SecretKey`).

Every required variable is declared in `MoneyManager.Infrastructure/Configuration/EnvironmentRequirements.cs`
(one list per service: `OperationalApi`, `BackofficeApi`, `Worker`). Each `Program.cs` validates it right
after `Build()`:

```csharp
var environmentReport = EnvironmentValidator.Validate(
    "MoneyManager.Api.Operational", app.Configuration, EnvironmentRequirements.OperationalApi);
EnvironmentValidator.ReportOrThrow(environmentReport, app.Services, failOnCritical: !app.Environment.IsDevelopment());
```

`Critical` requirements abort startup outside Development; `Feature` requirements log an `[EnvCheck]` error,
write an `EnvironmentValidation` ProcessLog and make `/health` report `degraded`. When adding a secret or an
external integration, add its requirement to the matching lists. When reading a secret, treat
`EnvironmentValidator.IsPlaceholder(value)` as "not configured", because .NET does not expand `${...}` placeholders.

---

## 5. Good Practices Observed in This Codebase

- **User isolation**: Filter user-scoped queries by `UserId`. The generic `GetByIdAsync`
  currently filters only by ID, so the caller must check `account.UserId != userId`
  and deletion status before using the result.

- **Soft delete for regular CRUD**: User entities are deleted by setting `IsDeleted = true`. Physical deletes are intentional and limited to the LGPD account-deletion flow (`AccountDeletionService`, via `DeleteManyByUserIdAsync`), the admin deletion of inactive accounts (run by the Worker's `InactiveAccountDeletionWorker` through `DeleteUserAccountAsAdminAsync`), the Backoffice orphan user-data cleanup (`OrphanUserDataCleanupService`, via `DeleteManyByUserIdsAsync`) and unlinking a bank connection.

- **Single list of user-data collections (LGPD)**: every MongoDB collection that stores user data must be registered in `UserDataCollections.All` (`MoneyManager.Application/Services/UserDataCollections.cs`), in the right deletion position (sources → entries and invoices → registrations → preferences and other data). `AccountDeletionService` iterates this list to delete the user's data (the user document is deleted last) and to count it before deletion with `IRepository<T>.CountByUserIdAsync`, which counts in the database without loading documents. `UserDataCollections.CountPerCollectionAsync(unitOfWork, userId)` returns that count per collection. The password-protected `DeleteUserAccountAsync` and the administrative `DeleteUserAccountAsAdminAsync` (no password, returns an `AccountDeletionResult` with the deleted count per collection) share one private core. `OrphanUserDataCleanupService` (Backoffice maintenance) uses the same list, with `IRepository<T>.GetDistinctUserIdsAsync`, `IRepository<T>.DeleteManyByUserIdsAsync` and `IUserRepository.GetAllIdsAsync`, to find and delete documents whose `userId` no longer matches any user. An entity with `UserId` that must intentionally be kept goes to `UserDataCollections.Exceptions` with a justification (today only `InactiveAccountDeletionRequest`, the admin's deletion request, which holds just the user ID and records the outcome of the deletion itself). `UserDataCollectionsTests` fails when an entity in `MoneyManager.Domain.Entities` with a `UserId` property is in neither list, and checks that each collection name matches the one used by `UnitOfWork`.

  ```csharp
  // MoneyManager.Application/Services/UserDataCollections.cs
  Create<PatrimonyBucket>("patrimony_buckets", u => u.PatrimonyBuckets),
  ```

- **Atomic counters with a pipeline upsert**: when concurrent requests update the same per-user document (e.g. `UserPresenceRepository`), use one `UpdateOneAsync` with `IsUpsert = true` and an update pipeline (`$set` with `$ifNull`/`$add`/`$cond` over the current values) instead of reading and replacing the document. A unique index on the filter field keeps one document per user; the repository retries once on a duplicate-key error from a simultaneous first insert. Expose the stages as static `Build...` methods so tests can check them without a database.

- **Optimistic concurrency**: `Repository<T>.UpdateAsync` checks a `version` field and increments it. If the document was updated concurrently, it throws `ConcurrencyException` (→ HTTP 409).

- **Idempotent transaction creation**: `Transaction.ClientRequestId` allows the client to send a unique key per creation attempt. If the same key is seen again, the existing transaction is returned without creating a duplicate.

- **Rate limiting on auth endpoints**: Fixed-window limiter (10 req/min) applied to the `auth` policy on login/register endpoints.
- **Rate limiting on the assistant**: the `assistant` policy (`RateLimiting/AssistantRateLimiterPolicy.cs`, an `IRateLimiterPolicy<string>`) gives each user a one-minute fixed window of `Assistant:RateLimitPerMinute` questions and answers `429` in the `ApiErrorResponse` format with `Retry-After`. It partitions by the JWT user, so `app.UseRateLimiter()` runs **after** `app.UseAuthentication()` in `Program.cs`.
- **Rate limiting on public e-mail preference links**: the `email-preferences` policy (`RateLimiting/EmailPreferencesRateLimiterPolicy.cs`) gives each IP a one-minute fixed window of 20 requests on `EmailPreferencesController`. It is separate from the global `auth` fixed window so that mailbox providers' one-click unsubscribes never compete with logins.

- **Token blacklist for logout and account deletion**: `ITokenBlacklistService` (in-memory) tracks revoked JTIs so logout is effective within the token's remaining lifetime. `HttpContext.EndSession(blacklist)` (`Extensions/SessionTerminationExtensions.cs`) revokes the current JTI and deletes the `mm_access_token` and `mm_refresh_token` cookies; it is used by `AuthController.Logout` and, after a successful deletion, by `AccountDeletionController.DeleteAccount`. The list is per instance and lost on restart, which is acceptable while the API runs as a single instance (the access token expires in 1 hour and the refresh token stops working once the user is gone). `AuthController.Logout` also calls `IAuthService.RevokeRefreshTokenAsync` before `EndSession`, so the refresh token cannot renew the session afterwards; a failure there is logged and does not block the logout.

- **HttpClient from factory**: External integrations use `IHttpClientFactory.CreateClient("<name>")` — never `new HttpClient()`. The Anthropic SDK client is built by `AddAnthropicClient` on the factory's `"anthropic"` client.

- **Process logging for multi-step operations**: `IProcessLogger` is injected into services that perform complex workflows (e.g., `TransactionService`, `AuthService`). Logs are structured JSON with elapsed-time steps.

- **NLog structured logging**: Log messages use structured parameters (`{UserId}`, `{SavingsGoalId}`) rather than string interpolation so the log provider can index them.

- **Centralized error response shape**: All errors — whether from middleware or from explicit controller returns — go through `ApiErrorResponseFactory` and produce the same `ApiErrorResponse` structure with `StatusCode`, `Message`, `Errors[]`, `TraceId`, `Path`, and `TimestampUtc`.

- **Validation in Application, not Services**: `FluentValidation` validators are in `MoneyManager.Application/Validators/` and invoked at the controller boundary before calling the service.

- **Options pattern with `ValidateOnStart()`**: Worker schedule options use `AddOptions<T>().Bind(...).ValidateOnStart()` so misconfigured deployments fail fast at startup.

---

## 6. What NOT to Do

### Business logic in controllers

```csharp
// WRONG — controller performs business logic
[HttpPost]
public async Task<IActionResult> Create([FromBody] CreateTransactionRequestDto request)
{
    var account = await _unitOfWork.Accounts.GetByIdAsync(request.AccountId);
    if (account == null) return NotFound();
    var tx = new Transaction { /* ... */ };
    await _unitOfWork.Transactions.AddAsync(tx);
    return Ok(tx);
}

// CORRECT — controller delegates to service
[HttpPost]
public async Task<IActionResult> Create([FromBody] CreateTransactionRequestDto request)
{
    var validation = await _validator.ValidateAsync(request);
    if (!validation.IsValid) return this.ApiValidationError(validation.Errors);

    var result = await _transactionService.CreateAsync(HttpContext.GetUserId(), request);
    return CreatedAtAction(nameof(GetById), new { id = result.Id }, result);
}
```

### Direct MongoDB queries outside repositories

```csharp
// WRONG — bypasses repository pattern
var col = _mongoContext.GetCollection<Transaction>("transactions");
var filter = Builders<Transaction>.Filter.Eq(t => t.UserId, userId);
var result = await col.Find(filter).ToListAsync();

// CORRECT — use IUnitOfWork
var result = await _unitOfWork.Transactions.GetByUserIdAsync(userId);
```

### Validation inside services

```csharp
// WRONG — validation in service
public async Task<CategoryResponseDto> CreateAsync(string userId, CreateCategoryRequestDto request)
{
    if (string.IsNullOrEmpty(request.Name))
        throw new ArgumentException("Name required");
    // ...
}

// CORRECT — validation in the validator class (Application/Validators/) and invoked in controller
```

### Instantiating services with `new`

```csharp
// WRONG
public class TransactionsController
{
    private readonly ITransactionService _service = new TransactionService(/* ... */);
}

// CORRECT — constructor injection
public TransactionsController(ITransactionService transactionService)
{
    _transactionService = transactionService;
}
```

### Referencing Infrastructure from Application or Domain

```csharp
// WRONG — Application depending on Infrastructure
// MoneyManager.Application/Services/CategoryService.cs
using MoneyManager.Infrastructure.Repositories; // FORBIDDEN

// CORRECT — Application depends only on Domain interfaces
using MoneyManager.Domain.Interfaces; // IRepository<Category> from IUnitOfWork
```

### Physical deletes instead of soft deletes

```csharp
// WRONG
await _unitOfWork.Categories.DeleteAsync(id);

// CORRECT
var category = await _unitOfWork.Categories.GetByIdAsync(id);
category.IsDeleted = true;
await _unitOfWork.Categories.UpdateAsync(category);
```

### Using `.Result` or `.Wait()` on async calls

```csharp
// WRONG
var result = _transactionService.CreateAsync(userId, request).Result;

// CORRECT
var result = await _transactionService.CreateAsync(userId, request);
```

### Ignoring `UserId` isolation in queries

```csharp
// WRONG — returns any user's category
var category = await _unitOfWork.Categories.GetByIdAsync(id);
return MapToDto(category);

// CORRECT — validates ownership
var category = await _unitOfWork.Categories.GetByIdAsync(id);
if (category == null || category.UserId != userId || category.IsDeleted)
    throw new KeyNotFoundException("Category not found");
return MapToDto(category);
```

---

## 7. .NET Version Notes

This codebase targets **net10.0** for all projects (some `Microsoft.*` packages are still on the 9.0.x line). The following modern C#/ASP.NET Core features are in use:

- **Primary constructors** (C# 12) — used in Worker services:
  ```csharp
  internal sealed class ScheduledTransactionWorker(
      ILogger<ScheduledTransactionWorker> logger,
      IOptions<WorkerOptions> options,
      IOptions<ScheduleOptions> scheduleOptions,
      ITimeProvider timeProvider,
      WorkerCommandQueueService commandQueue,
      IServiceScopeFactory scopeFactory) : BackgroundService
  ```

- **Collection expressions** (C# 12) — used throughout:
  ```csharp
  public List<string> Tags { get; set; } = [];
  List<string> errors = [];
  ```

- **`switch` expression for status codes** — used in `ExceptionHandlingMiddleware` and `ApiErrorResponseFactory`

- **`JsonStringEnumConverter`** — registered globally in `Program.cs` so enum values are serialized as strings in JSON responses

- **`ClockSkew = TimeSpan.Zero`** on JWT validation — tokens expire exactly at their `exp` claim with no tolerance buffer

- **`ForwardedHeaders`** middleware configured for Railway (proxy-behind-HTTPS deployment)

No .NET 10–specific APIs are in use at the time of writing; the features above are available since C# 12 / .NET 8.
