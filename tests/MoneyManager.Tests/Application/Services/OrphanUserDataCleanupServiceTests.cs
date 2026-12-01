using Microsoft.Extensions.Logging;
using MoneyManager.Application.Services;
using MoneyManager.Domain.Interfaces;
using NSubstitute;
using Xunit;

namespace MoneyManager.Tests.Application.Services;

public class OrphanUserDataCleanupServiceTests
{
    private const string ExistingUser = "6650a1b2c3d4e5f6a7b8c9d0";
    private const string SoftDeletedUser = "6650a1b2c3d4e5f6a7b8c9d1";
    private const string DeletedUserA = "6650a1b2c3d4e5f6a7b8c9e0";
    private const string DeletedUserB = "6650a1b2c3d4e5f6a7b8c9e1";

    private readonly IUnitOfWork _unitOfWork = Substitute.For<IUnitOfWork>();
    private readonly ILogger<OrphanUserDataCleanupService> _logger = Substitute.For<ILogger<OrphanUserDataCleanupService>>();
    private readonly OrphanUserDataCleanupService _service;

    // Base em memória: para cada coleção, o userId de cada documento (null ou vazio = sem dono)
    private readonly Dictionary<string, List<string?>> _documents = new();
    private readonly Dictionary<string, object> _repositories = new();
    private List<string> _existingUserIds = [ExistingUser, SoftDeletedUser];

    public OrphanUserDataCleanupServiceTests()
    {
        _unitOfWork.Users.GetAllIdsAsync().Returns(_ => Task.FromResult<IReadOnlyList<string>>(_existingUserIds));

        foreach (var collection in UserDataCollections.All)
        {
            _documents[collection.CollectionName] = [];
            _repositories[collection.CollectionName] = ConfigureRepository(collection);
        }

        _service = new OrphanUserDataCleanupService(_unitOfWork, _logger);
    }

    [Fact]
    public async Task SimulateAsync_ShouldCountOnlyDocumentsOfNonexistentUsersAndDeleteNothing()
    {
        // Arrange
        ArrangeMixedData();
        var before = Snapshot();

        // Act
        var result = await _service.SimulateAsync();

        // Assert
        Assert.False(result.Executed);
        Assert.Equal(6, result.TotalDocuments);
        Assert.Equal(2, result.OrphanUserIds);
        Assert.Equal(UserDataCollections.All.Count, result.Collections.Count);
        AssertCollection(result, "transactions", orphanUserIds: 2, documents: 3);
        AssertCollection(result, "credit_cards", orphanUserIds: 1, documents: 2);
        AssertCollection(result, "user_reports", orphanUserIds: 1, documents: 1);
        AssertCollection(result, "accounts", orphanUserIds: 0, documents: 0);
        Assert.Equal(before, Snapshot());
        Assert.Equal(0, DeleteCalls());
    }

    [Fact]
    public async Task ExecuteAsync_ShouldDeleteExactlyTheDocumentsCountedBySimulation()
    {
        // Arrange
        ArrangeMixedData();
        var simulation = await _service.SimulateAsync();

        // Act
        var result = await _service.ExecuteAsync();

        // Assert
        Assert.True(result.Executed);
        Assert.Equal(simulation.TotalDocuments, result.TotalDocuments);
        foreach (var simulated in simulation.Collections)
        {
            var executed = result.Collections.Single(c => c.CollectionName == simulated.CollectionName);
            Assert.Equal(simulated.Documents, executed.Documents);
        }

        // Ficam os documentos de usuários existentes (inclusive com IsDeleted) e os sem userId
        Assert.Equal([ExistingUser, SoftDeletedUser, null, ""], _documents["transactions"]);
        Assert.Equal([ExistingUser], _documents["credit_cards"]);
        Assert.Equal([ExistingUser], _documents["accounts"]);
        Assert.Empty(_documents["user_reports"]);
    }

    [Fact]
    public async Task ExecuteAsync_ShouldPassOnlyOrphanUserIdsToDeletion()
    {
        // Arrange
        ArrangeMixedData();

        // Act
        await _service.ExecuteAsync();

        // Assert
        var transactionDeletes = DeletedUserIdsPassedTo("transactions");
        var ids = Assert.Single(transactionDeletes);
        Assert.Equal([DeletedUserA, DeletedUserB], ids.OrderBy(i => i));
        Assert.Empty(DeletedUserIdsPassedTo("accounts"));
    }

    [Fact]
    public async Task SimulateAsync_ShouldIgnoreEmptyOrWhitespaceUserIds()
    {
        // Arrange — o repositório devolve ids vazios: o serviço não os considera órfãos
        _documents["budgets"].AddRange(["", "   ", null]);

        // Act
        var simulation = await _service.SimulateAsync();
        var execution = await _service.ExecuteAsync();

        // Assert
        Assert.Equal(0, simulation.TotalDocuments);
        Assert.Equal(0, execution.TotalDocuments);
        Assert.Equal(0, DeleteCalls());
        Assert.Equal(3, _documents["budgets"].Count);
    }

    [Fact]
    public async Task ExecuteAsync_WhenThereAreNoOrphans_ShouldReturnZeroAndNotDelete()
    {
        // Arrange
        _documents["transactions"].AddRange([ExistingUser, SoftDeletedUser]);

        // Act
        var result = await _service.ExecuteAsync();

        // Assert
        Assert.Equal(0, result.TotalDocuments);
        Assert.Equal(0, result.OrphanUserIds);
        Assert.Equal(0, DeleteCalls());
        Assert.Equal(2, _documents["transactions"].Count);
    }

    [Fact]
    public async Task ExecuteAsync_RunTwice_ShouldReturnZeroTheSecondTime()
    {
        // Arrange
        ArrangeMixedData();

        // Act
        var first = await _service.ExecuteAsync();
        var second = await _service.ExecuteAsync();

        // Assert
        Assert.Equal(6, first.TotalDocuments);
        Assert.Equal(0, second.TotalDocuments);
        Assert.All(second.Collections, c => Assert.Equal(0, c.Documents));
    }

    [Fact]
    public async Task ExecuteAsync_WhenNoUserIsFound_ShouldAbortWithoutDeleting()
    {
        // Arrange — proteção: sem usuários lidos, tudo pareceria órfão
        ArrangeMixedData();
        _existingUserIds = [];

        // Act & Assert
        await Assert.ThrowsAsync<InvalidOperationException>(() => _service.ExecuteAsync());
        Assert.Equal(0, DeleteCalls());
    }

    [Fact]
    public async Task SimulateAsync_ShouldNotLogUserIds()
    {
        // Arrange
        ArrangeMixedData();

        // Act
        await _service.SimulateAsync();

        // Assert — logs só com nomes de coleções e quantidades
        foreach (var call in _logger.ReceivedCalls().Where(c => c.GetMethodInfo().Name == nameof(ILogger.Log)))
        {
            var message = call.GetArguments()[2]!.ToString()!;
            Assert.DoesNotContain(DeletedUserA, message);
            Assert.DoesNotContain(DeletedUserB, message);
            Assert.DoesNotContain(ExistingUser, message);
        }
    }

    private void ArrangeMixedData()
    {
        _documents["transactions"].AddRange([ExistingUser, SoftDeletedUser, DeletedUserA, DeletedUserA, DeletedUserB, null, ""]);
        _documents["credit_cards"].AddRange([ExistingUser, DeletedUserB, DeletedUserB]);
        _documents["accounts"].Add(ExistingUser);
        _documents["user_reports"].Add(DeletedUserA);
    }

    private object ConfigureRepository(UserDataCollection collection)
    {
        // O IUnitOfWork substituto devolve sempre o mesmo repositório substituto em cada propriedade
        var property = typeof(IUnitOfWork).GetProperties().Single(p =>
            typeof(IRepository<>).MakeGenericType(collection.EntityType).IsAssignableFrom(p.PropertyType));
        var repository = property.GetValue(_unitOfWork)!;
        var repositoryInterface = typeof(IRepository<>).MakeGenericType(collection.EntityType);
        var documents = _documents[collection.CollectionName];

        var distinct = (Task<IReadOnlyList<string>>)repositoryInterface
            .GetMethod(nameof(IRepository<object>.GetDistinctUserIdsAsync))!
            .Invoke(repository, null)!;
        distinct.Returns(_ => Task.FromResult<IReadOnlyList<string>>(
            documents.Where(id => id != null).Select(id => id!).Distinct().ToList()));

        var count = (Task<long>)repositoryInterface
            .GetMethod(nameof(IRepository<object>.CountByUserIdAsync))!
            .Invoke(repository, [Arg.Any<string>()])!;
        count.Returns(ci => Task.FromResult((long)documents.Count(id => id == ci.Arg<string>())));

        var delete = (Task<long>)repositoryInterface
            .GetMethod(nameof(IRepository<object>.DeleteManyByUserIdsAsync))!
            .Invoke(repository, [Arg.Any<IEnumerable<string>>()])!;
        delete.Returns(ci =>
        {
            var ids = ci.Arg<IEnumerable<string>>().ToHashSet();
            return Task.FromResult((long)documents.RemoveAll(id => id != null && ids.Contains(id)));
        });

        return repository;
    }

    private Dictionary<string, string> Snapshot()
        => _documents.ToDictionary(d => d.Key, d => string.Join(",", d.Value.Select(v => v ?? "<null>")));

    private int DeleteCalls()
        => _repositories.Values.Sum(r => r.ReceivedCalls().Count(c =>
            c.GetMethodInfo().Name == nameof(IRepository<object>.DeleteManyByUserIdsAsync)));

    private List<IEnumerable<string>> DeletedUserIdsPassedTo(string collectionName)
        => _repositories[collectionName].ReceivedCalls()
            .Where(c => c.GetMethodInfo().Name == nameof(IRepository<object>.DeleteManyByUserIdsAsync))
            .Select(c => (IEnumerable<string>)c.GetArguments()[0]!)
            .ToList();

    private static void AssertCollection(
        MoneyManager.Application.DTOs.Response.OrphanUserDataCleanupResponseDto result,
        string collectionName,
        int orphanUserIds,
        long documents)
    {
        var collection = result.Collections.Single(c => c.CollectionName == collectionName);
        Assert.Equal(orphanUserIds, collection.OrphanUserIds);
        Assert.Equal(documents, collection.Documents);
    }
}
