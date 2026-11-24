using ArangoDBNetStandard.DatabaseApi.Models;
using ArangoDBNetStandard.DatabaseApi;
using ArangoDBNetStandard.Transport.Http;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using ArangoDBNetStandard.CollectionApi.Models;
using ArangoDBNetStandard;
using ArangoDBNetStandard.DocumentApi.Models;
using MySqlX.XDevAPI;

namespace ValuePulse.Backend.Repository.Graph
{
    public class ArangoDBService
    {
        public ArangoDBService()
        {

        }
        public async Task CreateDB()
        {
            // You must use the _system database to create databases
            using (var systemDbTransport = HttpApiTransport.UsingBasicAuth(
                new Uri("http://172.191.188.214:8529/"),
                "_system",
                "root",
                "***REMOVED***!"))
            {
                var systemDb = new DatabaseApiClient(systemDbTransport);

                // Create a new database with one user.
                await systemDb.PostDatabaseAsync(
                    new PostDatabaseBody
                    {
                        Name = "ValuePulse",
                        Users = new List<DatabaseUser>
                        {
                new DatabaseUser
                {
                    Username = "***REMOVED***",
                    Passwd = "valuepulse!Root"
                }
                        }
            });
            }
        }



        public async void CreateCollection()
        {
            // Use our new database, with basic auth credentials for the user jlennon.
            var transport = HttpApiTransport.UsingBasicAuth(
                new Uri("http://localhost:8529"),
                "arangodb-net-standard",
                "jlennon",
                "yoko123");

            var adb = new ArangoDBClient(transport);

            // Create a collection in the database
            await adb.Collection.PostCollectionAsync(
                new PostCollectionBody
                {
                    Name = "MyCollection"
                    // A whole heap of other options exist to define key options, 
                    // sharding options, etc
                });
        }

        public async void CreateDocument()
        {
            // Use our new database, with basic auth credentials for the user jlennon.
            var transport = HttpApiTransport.UsingBasicAuth(
                new Uri("http://localhost:8529"),
                "arangodb-net-standard",
                "jlennon",
                "yoko123");

            var adb = new ArangoDBClient(transport);

            // Create document in the collection using anonymous type
            await adb.Document.PostDocumentAsync(
                "MyCollection",
                new
                {
                    MyProperty = "Value"
                });

            //// Create document in the collection using strong type
            //await adb.Document.PostDocumentAsync(
            //    "MyCollection",
            //    new MyClass
            //    {
            //        ItemNumber = 123456,
            //        Description = "Some item"
            //    });
        }
    }
}


