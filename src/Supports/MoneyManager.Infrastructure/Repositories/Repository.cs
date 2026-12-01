using MongoDB.Bson;
using MongoDB.Driver;
using MoneyManager.Domain.Exceptions;
using MoneyManager.Domain.Interfaces;
using MoneyManager.Infrastructure.Data;

namespace MoneyManager.Infrastructure.Repositories;

public class Repository<T> : IRepository<T> where T : class
{
    protected readonly IMongoCollection<T> Collection;

    public Repository(MongoContext context, string collectionName)
    {
        Collection = context.GetCollection<T>(collectionName);
    }

    public virtual async Task<T?> GetByIdAsync(string id)
    {
        var filter = Builders<T>.Filter.Eq("_id", MongoDB.Bson.ObjectId.Parse(id));
        return await Collection.Find(filter).FirstOrDefaultAsync();
    }

    public virtual async Task<IEnumerable<T>> GetAllAsync()
    {
        return await Collection.Find(Builders<T>.Filter.Empty).ToListAsync();
    }

    public virtual async Task<T> AddAsync(T entity)
    {
        await Collection.InsertOneAsync(entity);
        return entity;
    }

    public virtual async Task<T> UpdateAsync(T entity)
    {
        var entityType = entity.GetType();
        var id = entityType.GetProperty("Id")?.GetValue(entity);
        var filter = Builders<T>.Filter.Eq("_id", MongoDB.Bson.ObjectId.Parse(id?.ToString() ?? ""));

        var versionProp = entityType.GetProperty("Version");
        if (versionProp != null)
        {
            var currentVersion = (int)(versionProp.GetValue(entity) ?? 1);
            filter = filter & (Builders<T>.Filter.Eq("version", currentVersion) | Builders<T>.Filter.Not(Builders<T>.Filter.Exists("version")));
            versionProp.SetValue(entity, currentVersion + 1);

            var result = await Collection.ReplaceOneAsync(filter, entity);
            if (result.ModifiedCount == 0)
            {
                versionProp.SetValue(entity, currentVersion);
                throw new ConcurrencyException();
            }
        }
        else
        {
            await Collection.ReplaceOneAsync(filter, entity);
        }

        return entity;
    }

    public virtual async Task DeleteAsync(string id)
    {
        var filter = Builders<T>.Filter.Eq("_id", MongoDB.Bson.ObjectId.Parse(id));
        await Collection.DeleteOneAsync(filter);
    }

    public virtual async Task<IEnumerable<T>> GetByUserIdAsync(string userId)
    {
        var filter = Builders<T>.Filter.Eq("userId", userId);
        return await Collection.Find(filter).ToListAsync();
    }

    public virtual async Task DeleteManyByUserIdAsync(string userId)
    {
        var filter = Builders<T>.Filter.Eq("userId", userId);
        await Collection.DeleteManyAsync(filter);
    }

    // Conta no banco os documentos do usuário, sem carregá-los em memória
    public virtual async Task<long> CountByUserIdAsync(string userId)
    {
        var filter = Builders<T>.Filter.Eq("userId", userId);
        return await Collection.CountDocumentsAsync(filter);
    }

    // Documentos com userId nulo, ausente ou vazio nunca entram no resultado
    public virtual async Task<IReadOnlyList<string>> GetDistinctUserIdsAsync()
    {
        var filter = Builders<T>.Filter.And(
            Builders<T>.Filter.Type("userId", BsonType.String),
            Builders<T>.Filter.Ne("userId", string.Empty));
        var cursor = await Collection.DistinctAsync<string>("userId", filter);
        return await cursor.ToListAsync();
    }

    public virtual async Task<long> DeleteManyByUserIdsAsync(IEnumerable<string> userIds)
    {
        var ids = userIds.Where(id => !string.IsNullOrWhiteSpace(id)).Distinct().ToList();
        if (ids.Count == 0)
        {
            return 0;
        }

        var filter = Builders<T>.Filter.In("userId", ids);
        var result = await Collection.DeleteManyAsync(filter);
        return result.DeletedCount;
    }
}
