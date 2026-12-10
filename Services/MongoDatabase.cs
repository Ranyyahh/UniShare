using System;
using System.Configuration;
using MongoDB.Bson;
using MongoDB.Driver;
using UniShare.Models;

namespace UniShare.Services
{
    public static class MongoDatabase
    {
        private static readonly Lazy<IMongoDatabase> Database = new Lazy<IMongoDatabase>(() =>
        {
            var uri = Environment.GetEnvironmentVariable("MONGODB_URI") ?? ConfigurationManager.AppSettings["MongoDbUri"] ?? "mongodb://127.0.0.1:27017";
            var client = new MongoClient(uri);
            var dbName = Environment.GetEnvironmentVariable("MONGODB_DATABASE") ?? ConfigurationManager.AppSettings["MongoDbName"] ?? "UniShare";
            var database = client.GetDatabase(dbName);
            BackfillUserIds(database);
            return database;
        });

        private static void BackfillUserIds(IMongoDatabase database)
        {
            var users = database.GetCollection<BsonDocument>("users");
            var missingUserId = Builders<BsonDocument>.Filter.Exists("userId", false) |
                                Builders<BsonDocument>.Filter.Eq("userId", BsonNull.Value) |
                                Builders<BsonDocument>.Filter.Eq("userId", ObjectId.Empty);
            foreach (var user in users.Find(missingUserId).ToList())
            {
                var mongoId = user.GetValue("_id", BsonNull.Value);
                if (!mongoId.IsObjectId || mongoId.AsObjectId == ObjectId.Empty) continue;
                users.UpdateOne(
                    Builders<BsonDocument>.Filter.Eq("_id", mongoId) & missingUserId,
                    Builders<BsonDocument>.Update.Set("userId", mongoId));
            }
        }

        public static IMongoCollection<UserDocument> Users { get { return Database.Value.GetCollection<UserDocument>("users"); } }
        public static IMongoCollection<VerificationApplicationDocument> Verifications { get { return Database.Value.GetCollection<VerificationApplicationDocument>("verificationApplications"); } }
        public static IMongoCollection<AuditLogDocument> AuditLogs { get { return Database.Value.GetCollection<AuditLogDocument>("auditLogs"); } }
        public static IMongoCollection<BsonDocument> Disputes { get { return Database.Value.GetCollection<BsonDocument>("disputes"); } }
        public static IMongoCollection<BsonDocument> NoShowIncidents { get { return Database.Value.GetCollection<BsonDocument>("noShowIncidents"); } }
        public static IMongoCollection<BsonDocument> AccountRestrictions { get { return Database.Value.GetCollection<BsonDocument>("accountRestrictions"); } }
        public static IMongoCollection<ItemDocument> Items { get { return Database.Value.GetCollection<ItemDocument>("items"); } }
        public static IMongoCollection<BsonDocument> ItemImages { get { return Database.Value.GetCollection<BsonDocument>("itemImages"); } }
        public static IMongoCollection<BsonDocument> Bookings { get { return Database.Value.GetCollection<BsonDocument>("bookings"); } }
        public static IMongoCollection<BsonDocument> BookingLocks { get { return Database.Value.GetCollection<BsonDocument>("bookingLocks"); } }
        public static IMongoCollection<BsonDocument> Rentals { get { return Database.Value.GetCollection<BsonDocument>("rentals"); } }
        public static IMongoCollection<BsonDocument> Ratings { get { return Database.Value.GetCollection<BsonDocument>("ratings"); } }
        public static IMongoCollection<BsonDocument> Notifications { get { return Database.Value.GetCollection<BsonDocument>("notifications"); } }
        public static IMongoCollection<BsonDocument> NotificationReads { get { return Database.Value.GetCollection<BsonDocument>("notificationReads"); } }
        public static IMongoCollection<BsonDocument> Payments { get { return Database.Value.GetCollection<BsonDocument>("payments"); } }
        public static IMongoCollection<BsonDocument> LateFees { get { return Database.Value.GetCollection<BsonDocument>("lateFees"); } }
        public static IMongoCollection<BsonDocument> Handovers { get { return Database.Value.GetCollection<BsonDocument>("handovers"); } }
        public static IMongoCollection<BsonDocument> Returns { get { return Database.Value.GetCollection<BsonDocument>("returns"); } }
        public static IMongoCollection<BsonDocument> ConditionRecords { get { return Database.Value.GetCollection<BsonDocument>("conditionRecords"); } }
        public static IMongoCollection<BsonDocument> Conversations { get { return Database.Value.GetCollection<BsonDocument>("conversations"); } }
        public static IMongoCollection<BsonDocument> Messages { get { return Database.Value.GetCollection<BsonDocument>("messages"); } }
    }
}
