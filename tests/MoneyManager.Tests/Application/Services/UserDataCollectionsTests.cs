using System.Reflection;
using MoneyManager.Application.Services;
using MoneyManager.Domain.Entities;
using MoneyManager.Domain.Interfaces;
using MoneyManager.Infrastructure.Data;
using MoneyManager.Infrastructure.Repositories;
using Xunit;

namespace MoneyManager.Tests.Application.Services;

public class UserDataCollectionsTests
{
    private const string EntitiesNamespace = "MoneyManager.Domain.Entities";

    [Fact]
    public void Coverage_EveryDomainEntityWithUserId_ShouldBeListedOrExempted()
    {
        // Arrange
        var domainEntityTypes = typeof(User).Assembly.GetTypes()
            .Where(t => t.Namespace == EntitiesNamespace);

        // Act
        var uncovered = FindUncoveredEntityTypes(domainEntityTypes);

        // Assert
        Assert.True(
            uncovered.Count == 0,
            "Entidades com UserId fora de UserDataCollections.All e de UserDataCollections.Exceptions: "
            + string.Join(", ", uncovered.Select(t => t.Name))
            + ". Inclua a coleção na lista única para que seja apagada na exclusão de conta (LGPD).");
    }

    [Fact]
    public void Coverage_WithEntityWithUserIdOutsideBothLists_ShouldReportIt()
    {
        // Arrange — tipo fictício com UserId, sem criar entidade real no domínio
        Type[] candidateTypes = [typeof(Account), typeof(FakeUserOwnedEntity), typeof(FakeEntityWithoutUserId)];

        // Act
        var uncovered = FindUncoveredEntityTypes(candidateTypes);

        // Assert
        Assert.Equal([typeof(FakeUserOwnedEntity)], uncovered);
    }

    [Fact]
    public void All_ShouldContainTheTwentySixUserOwnedEntitiesWithoutRepetition()
    {
        // Act
        var entityTypes = UserDataCollections.All.Select(c => c.EntityType).ToList();
        var collectionNames = UserDataCollections.All.Select(c => c.CollectionName).ToList();

        // Assert
        Assert.Equal(26, UserDataCollections.All.Count);
        Assert.Equal(entityTypes.Count, entityTypes.Distinct().Count());
        Assert.Equal(collectionNames.Count, collectionNames.Distinct().Count());
        Assert.DoesNotContain(typeof(User), entityTypes);
    }

    [Fact]
    public void Exceptions_ShouldHaveJustificationAndNotOverlapWithAll()
    {
        // Act
        var listedTypes = UserDataCollections.All.Select(c => c.EntityType).ToHashSet();

        // Assert
        foreach (var exemption in UserDataCollections.Exceptions)
        {
            Assert.False(string.IsNullOrWhiteSpace(exemption.Justification));
            Assert.DoesNotContain(exemption.EntityType, listedTypes);
        }
    }

    [Fact]
    public void Exceptions_ShouldKeepOnlyTheInactiveAccountDeletionRequests()
    {
        // Act
        var exemptedTypes = UserDataCollections.Exceptions.Select(e => e.EntityType).ToList();

        // Assert — o pedido é o registro do resultado da exclusão e sobrevive a ela
        Assert.Equal([typeof(InactiveAccountDeletionRequest)], exemptedTypes);
    }

    [Fact]
    public void CollectionNames_ShouldMatchTheCollectionsUsedByUnitOfWork()
    {
        // Arrange — MongoClient não abre conexão ao ser criado; só lemos o nome das coleções
        var unitOfWork = new UnitOfWork(new MongoContext(new MongoSettings
        {
            ConnectionString = "mongodb://localhost:27017",
            DatabaseName = "moneymanager-tests",
        }));
        var unitOfWorkCollections = ReadUnitOfWorkCollectionNames(unitOfWork);

        // Assert
        foreach (var collection in UserDataCollections.All)
        {
            Assert.True(
                unitOfWorkCollections.TryGetValue(collection.EntityType, out var expectedName),
                $"O IUnitOfWork não expõe repositório para {collection.EntityType.Name}.");
            Assert.Equal(expectedName, collection.CollectionName);
        }
    }

    /// <summary>
    /// Devolve os tipos com propriedade pública <c>UserId</c> que não estão na lista única
    /// nem na lista de exceções.
    /// </summary>
    private static List<Type> FindUncoveredEntityTypes(IEnumerable<Type> candidateTypes)
    {
        var covered = UserDataCollections.All.Select(c => c.EntityType)
            .Concat(UserDataCollections.Exceptions.Select(e => e.EntityType))
            .ToHashSet();

        return candidateTypes
            .Where(t => t.IsClass && t.GetProperty("UserId", BindingFlags.Public | BindingFlags.Instance) != null)
            .Where(t => !covered.Contains(t))
            .ToList();
    }

    private static Dictionary<Type, string> ReadUnitOfWorkCollectionNames(UnitOfWork unitOfWork)
    {
        var result = new Dictionary<Type, string>();

        foreach (var property in typeof(IUnitOfWork).GetProperties())
        {
            var repositoryInterface = property.PropertyType.IsGenericType
                && property.PropertyType.GetGenericTypeDefinition() == typeof(IRepository<>)
                    ? property.PropertyType
                    : property.PropertyType.GetInterfaces().FirstOrDefault(i =>
                        i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IRepository<>));
            if (repositoryInterface == null)
            {
                continue;
            }

            var repository = property.GetValue(unitOfWork)!;
            var mongoCollection = repository.GetType()
                .GetField("Collection", BindingFlags.NonPublic | BindingFlags.Instance)!
                .GetValue(repository)!;
            var collectionNamespace = mongoCollection.GetType().GetProperty("CollectionNamespace")!
                .GetValue(mongoCollection)!;
            var collectionName = (string)collectionNamespace.GetType().GetProperty("CollectionName")!
                .GetValue(collectionNamespace)!;

            result[repositoryInterface.GetGenericArguments()[0]] = collectionName;
        }

        return result;
    }

    private sealed class FakeUserOwnedEntity
    {
        public string UserId { get; set; } = string.Empty;
    }

    private sealed class FakeEntityWithoutUserId
    {
        public string Id { get; set; } = string.Empty;
    }
}
