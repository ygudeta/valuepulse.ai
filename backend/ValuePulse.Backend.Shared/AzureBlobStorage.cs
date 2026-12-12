using Microsoft.WindowsAzure.Storage;
using Microsoft.WindowsAzure.Storage.Blob;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Processing;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace ValuePulse.Backend.Shared
{

    public class AzureBlobStorage
    {
        /// <summary>
        /// The storage account connection string, set once at startup from <c>Storage:Azure:ConnectionString</c>
        /// (env <c>Storage__Azure__ConnectionString</c>, user-secrets or a vault). Never put the key in code.
        /// </summary>
        public static string? ConnectionString { get; set; }

        private static string RequireConnectionString() =>
            string.IsNullOrWhiteSpace(ConnectionString) || ConnectionString.StartsWith("__")
                ? throw new InvalidOperationException("Azure Blob storage is not configured: set Storage:Azure:ConnectionString.")
                : ConnectionString;

        public CloudStorageAccount storageAccount;
        public CloudBlobContainer cloudBlobContainer;
        public CloudBlobClient cloudBlobClient;
        public Stream FileStream;

        public AzureBlobStorage()
        {
            storageAccount = null;
            cloudBlobContainer = null;
            string storageConnectionString = ConnectionString ?? "";

            CloudStorageAccount.TryParse(storageConnectionString, out storageAccount);
            FileStream = new MemoryStream();

        }

        public AzureBlobStorage(ContainerNames ContainerName)
        {
            storageAccount = null;
            cloudBlobContainer = null;
            FileStream = new MemoryStream();
            // not configured: the controllers using this still work; only image upload/read fails (with a clear message)
            if (string.IsNullOrWhiteSpace(ConnectionString) || ConnectionString.StartsWith("__")) return;
            string storageConnectionString = RequireConnectionString();
            CloudStorageAccount.TryParse(storageConnectionString, out storageAccount);

            cloudBlobClient = storageAccount.CreateCloudBlobClient();
            cloudBlobContainer = cloudBlobClient.GetContainerReference(ContainerName.ToString());
            FileStream = new MemoryStream();

        }


        //this method should run once during container setup
        public async Task CreateContainerAsync(ContainerNames ContainerName)
        {
            try
            {
                // Create the CloudBlobClient that represents the Blob storage endpoint for the storage account.
                CloudBlobClient cloudBlobClient = storageAccount.CreateCloudBlobClient();

                // Create a container called 'quickstartblobs' and append a GUID value to it to make the name unique. 
                cloudBlobContainer = cloudBlobClient.GetContainerReference(ContainerName.ToString());
                await cloudBlobContainer.CreateIfNotExistsAsync();

                // Set the permissions so the blobs are public. 
                // will change to shared access for other containers
                BlobContainerPermissions permissions = new BlobContainerPermissions
                {
                    PublicAccess = BlobContainerPublicAccessType.Off
                };
                await cloudBlobContainer.SetPermissionsAsync(permissions);
            }
            catch (Exception ex)
            {
            }
        }

        public async Task CreateContainerAsync(string ContainerName)
        {
            try
            {
                // Create the CloudBlobClient that represents the Blob storage endpoint for the storage account.
                CloudBlobClient cloudBlobClient = storageAccount.CreateCloudBlobClient();

                // Create a container called 'quickstartblobs' and append a GUID value to it to make the name unique. 
                cloudBlobContainer = cloudBlobClient.GetContainerReference(ContainerName.ToString());
                var res = await cloudBlobContainer.CreateIfNotExistsAsync();

                // Set the permissions so the blobs are public. 
                // will change to shared access for other containers
                BlobContainerPermissions permissions = new BlobContainerPermissions
                {
                    PublicAccess = BlobContainerPublicAccessType.Off
                };
                await cloudBlobContainer.SetPermissionsAsync(permissions);
            }
            catch (Exception ex)
            {
                throw ex;
            }
        }

        public async Task<string> UploadBlobAsync(string FinalFileName, ContainerNames containerName)
        {
            try
            {
                FileStream.Position = 0;
                cloudBlobClient = storageAccount.CreateCloudBlobClient();
                cloudBlobContainer = cloudBlobClient.GetContainerReference(containerName.ToString());
                CloudBlockBlob cloudBlockBlob = cloudBlobContainer.GetBlockBlobReference(FinalFileName);

                await cloudBlockBlob.UploadFromStreamAsync(FileStream);

                //publish message to queue

                string uri = cloudBlockBlob.Uri.ToString();


                return uri;
            }
            catch (Exception ex)
            {
                //other duplicate errors etc must be checked and returned here
                return null;
            }
            //what to return here
        }
        public async Task<string> UploadBlobAsync(string FinalFileName, string containerName)
        {
            try
            {
                FileStream.Position = 0;
                cloudBlobClient = storageAccount.CreateCloudBlobClient();
                cloudBlobContainer = cloudBlobClient.GetContainerReference(containerName.ToString());
                CloudBlockBlob cloudBlockBlob = cloudBlobContainer.GetBlockBlobReference(FinalFileName);

                await cloudBlockBlob.UploadFromStreamAsync(FileStream);

                //publish message to queue

                string uri = cloudBlockBlob.Uri.ToString();


                return uri;
            }
            catch (Exception ex)
            {
                //other duplicate errors etc must be checked and returned here
                return null;
            }
            //what to return here
        }

        public virtual async Task<string> UploadBlobFromBase64Async(string base64String, string FinalFileName, string containerName)
        {
            try
            {
                // 1. Convert the Base64 string to a byte array
                byte[] imageBytes = Convert.FromBase64String(base64String);

                // 2. Create a MemoryStream from the byte array
                using (var initialStream = new MemoryStream(imageBytes))
                {
                    // Ensure the stream position is at the beginning
                    initialStream.Position = 0;

                    // --- Added: Image Cropping using ImageSharp ---
                    using (Image image = Image.Load(initialStream))
                    {
                        // Determine the smaller dimension (width or height)
                        int smallestDimension = Math.Min(image.Width, image.Height);

                        // Calculate the cropping rectangle to get the center square
                        int x = (image.Width - smallestDimension) / 2;
                        int y = (image.Height - smallestDimension) / 2;
                        Rectangle cropRectangle = new Rectangle(x, y, smallestDimension, smallestDimension);

                        // Apply the cropping
                        image.Mutate(ctx => ctx.Crop(cropRectangle));

                        const int maxDimension = 256;
                        if (image.Width > maxDimension || image.Height > maxDimension)
                        {
                            // Resize while maintaining aspect ratio (which is already square after cropping)
                            // We set both dimensions to maxDimension as it's a square
                            image.Mutate(ctx => ctx.Resize(maxDimension, maxDimension));
                        }

                        // Create a new MemoryStream to save the cropped image
                        using (var croppedStream = new MemoryStream())
                        {
                            // Save the cropped image to the new stream
                            // You might want to specify the image format (e.g., Jpeg, Png) based on your needs
                            await image.SaveAsPngAsync(croppedStream); // Save as JPEG, adjust format if needed

                            // Ensure the cropped stream position is at the beginning for uploading
                            croppedStream.Position = 0;

                            CloudBlobClient cloudBlobClient = storageAccount.CreateCloudBlobClient();
                            CloudBlobContainer cloudBlobContainer = cloudBlobClient.GetContainerReference(containerName.ToLowerInvariant()); // Use ToLowerInvariant as container names must be lowercase

                            // Create the container if it doesn't exist
                            await cloudBlobContainer.CreateIfNotExistsAsync();

                            CloudBlockBlob cloudBlockBlob = cloudBlobContainer.GetBlockBlobReference(FinalFileName);

                            // Set Content-Disposition to 'inline' to display the image in the browser
                            cloudBlockBlob.Properties.ContentDisposition = "inline";

                            // 3. Upload the cropped stream to the blob
                            await cloudBlockBlob.UploadFromStreamAsync(croppedStream);

                            // publish message to queue (your existing logic)

                            string uri = cloudBlockBlob.Uri.ToString();

                            return uri;
                        }
                    }
                    // ---------------------------------------------
                }
            }
            catch (FormatException)
            {
                // Handle cases where the input string is not valid Base64
                // Log the error or return a specific error indicator
                Console.WriteLine("Error: Input string is not a valid Base64 string.");
                return null; // Or throw a custom exception
            }
            catch (StorageException ex)
            {
                // Handle Azure Storage specific errors (e.g., container not found, permissions)
                Console.WriteLine($"Azure Storage Error: {ex.Message}");
                // You might want to inspect ex.RequestInformation.ExtendedErrorInformation for more details
                return null; // Or throw a custom exception
            }
            catch (Exception ex)
            {
                // Handle other potential errors during the process
                Console.WriteLine($"An unexpected error occurred: {ex.Message}");
                return null; // Or throw a custom exception
            }
        }

        public async Task<string> UploadWaterMarkAsync(string FileName, ContainerNames containerName)
        {
            try
            {
                var name = FileName.Split('.');
                FileStream.Position = 0;
                cloudBlobClient = storageAccount.CreateCloudBlobClient();
                cloudBlobContainer = cloudBlobClient.GetContainerReference(containerName.ToString());
                CloudBlockBlob cloudBlockBlob = cloudBlobContainer.GetBlockBlobReference(FileName);
                await cloudBlockBlob.UploadFromStreamAsync(FileStream);
                return cloudBlockBlob.Uri.ToString();

            }
            catch (Exception ex)
            {
                //do something with exception log it to queue for processing?
                return null;
            }
        }

        public async Task<Stream> GetBlobStream(string fileName, ContainerNames ContainerName)
        {
            try
            {
                CloudBlobClient cloudBlobClient = storageAccount.CreateCloudBlobClient();
                cloudBlobContainer = cloudBlobClient.GetContainerReference(ContainerName.ToString());
                //BlobContinuationToken continuationToken = null;
                //BlobResultSegment resultSegment = null;
                CloudBlockBlob BlockBlob = cloudBlobContainer.GetBlockBlobReference(fileName);

                Stream file = new MemoryStream();
                await BlockBlob.DownloadToStreamAsync(file);
                return file;
            }
            catch (Exception ex)
            {
                return null;
            }
        }

        public string GetBlobUrl(string FileName, ContainerNames ContainerName)
        {
            CloudBlobClient cloudBlobClient = storageAccount.CreateCloudBlobClient();
            cloudBlobContainer = cloudBlobClient.GetContainerReference(ContainerName.ToString());

            CloudBlockBlob BlockBlob = cloudBlobContainer.GetBlockBlobReference(FileName);

            var sasConstraints = GenerateSASKey(ContainerName);

            string sasBlobToken = BlockBlob.GetSharedAccessSignature(sasConstraints);
            if (ContainerName.Equals(ContainerNames.maincontainer))
            {
                return BlockBlob.Uri + sasBlobToken;
            }
            else
            {
                // return "https://50lomicdn.azureedge.net/" + ContainerName.ToString() + "/" + FileName + sasBlobToken;
                return "https://elipicstockcdn.azureedge.net/" + ContainerName.ToString() + "/" + FileName + sasBlobToken;

            }
        }
        public string GetBlobUrl(string FileName, string ContainerName)
        {
            if(string.IsNullOrEmpty(FileName) || string.IsNullOrEmpty(ContainerName))
            {
                return null;
            }
            CloudBlobClient cloudBlobClient = storageAccount.CreateCloudBlobClient();
            cloudBlobContainer = cloudBlobClient.GetContainerReference(ContainerName.ToString());

            CloudBlockBlob BlockBlob = cloudBlobContainer.GetBlockBlobReference(FileName);
            var sasConstraints = GenerateSASKey(ContainerName);

            string sasBlobToken = BlockBlob.GetSharedAccessSignature(sasConstraints);
            return BlockBlob.Uri + sasBlobToken;
        }

        /// <summary>
        /// Deletes a blob if it is there. Fire-and-forget (async void), so it must never throw: a missing blob, an
        /// inline data: value or an unreachable account would otherwise take the whole process down.
        /// </summary>
        public virtual async void DeleteBlob(string FileName, string ContainerName)
        {
            try
            {
                if (storageAccount == null || string.IsNullOrWhiteSpace(FileName) || FileName.Length > 1024
                    || FileName.StartsWith("data:", StringComparison.OrdinalIgnoreCase) || FileName.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                    return;
                CloudBlobClient cloudBlobClient = storageAccount.CreateCloudBlobClient();
                var container = cloudBlobClient.GetContainerReference(ContainerName.ToString());
                await container.GetBlockBlobReference(FileName).DeleteIfExistsAsync();
            }
            catch (Exception)
            {
                // best effort: a leftover blob is harmless
            }
        }

        public SharedAccessBlobPolicy GenerateSASKey(ContainerNames ContainerName)
        {
            SharedAccessBlobPolicy sasConstraints = new SharedAccessBlobPolicy();

            if (ContainerName.Equals(ContainerNames.maincontainer))
            {
                sasConstraints.SharedAccessStartTime = DateTimeOffset.UtcNow.AddMinutes(-5);
                sasConstraints.SharedAccessExpiryTime = DateTimeOffset.UtcNow.AddMinutes(10);
            }
            else
            {
                var start = DateTimeOffset.MinValue;
                var end = DateTimeOffset.MaxValue;
                var Sunday = DateTime.Today.AddDays(-(int)DateTime.Today.DayOfWeek);
                var Sunday2 = DateTime.Today.AddDays(-(int)DateTime.Today.DayOfWeek + (int)DayOfWeek.Saturday);

                //sasConstraints.SharedAccessStartTime = Sunday.Date;
                //sasConstraints.SharedAccessExpiryTime = Sunday2.Date;

                sasConstraints.SharedAccessStartTime = start;
                sasConstraints.SharedAccessExpiryTime = end;
            }

            sasConstraints.Permissions = SharedAccessBlobPermissions.Read;

            return sasConstraints;
        }

        public SharedAccessBlobPolicy GenerateSASKey(string ContainerName)
        {
            SharedAccessBlobPolicy sasConstraints = new SharedAccessBlobPolicy();

            if (ContainerName.Equals(ContainerNames.maincontainer))
            {
                sasConstraints.SharedAccessStartTime = DateTimeOffset.UtcNow.AddDays(-5);
                sasConstraints.SharedAccessExpiryTime = DateTimeOffset.UtcNow.AddDays(10);
            }
            else
            {
                var start = DateTimeOffset.MinValue;
                var end = DateTimeOffset.MaxValue;
                var Sunday = DateTime.Today.AddDays(-(int)DateTime.Today.DayOfWeek);
                var Sunday2 = DateTime.Today.AddDays(-(int)DateTime.Today.DayOfWeek + (int)DayOfWeek.Saturday);

                //sasConstraints.SharedAccessStartTime = Sunday.Date;
                //sasConstraints.SharedAccessExpiryTime = Sunday2.Date;

                sasConstraints.SharedAccessStartTime = start;
                sasConstraints.SharedAccessExpiryTime = end;
            }

            sasConstraints.Permissions = SharedAccessBlobPermissions.Read;

            return sasConstraints;
        }
        public void SecureBlob()
        {

        }

        public async Task<List<string>> GetThumbnailUrls(ContainerNames ContainerName)
        {
            List<string> thumbnailUrls = new List<string>();

            CloudBlobClient cloudBlobClient = storageAccount.CreateCloudBlobClient();

            CloudBlobContainer container = cloudBlobClient.GetContainerReference(ContainerName.ToString());

            BlobContinuationToken continuationToken = null;
            BlobResultSegment resultSegment = null;

            //Call ListBlobsSegmentedAsync and enumerate the result segment returned, while the continuation token is non-null.
            //When the continuation token is null, the last page has been returned and execution can exit the loop.
            do
            {
                //This overload allows control of the page size. You can return all remaining results by passing null for the maxResults parameter,
                //or by calling a different overload.
                resultSegment = await container.ListBlobsSegmentedAsync("", true, BlobListingDetails.All, 10, continuationToken, null, null);

                foreach (var blobItem in resultSegment.Results)
                {
                    CloudBlockBlob blob = blobItem as CloudBlockBlob;
                    //Set the expiry time and permissions for the blob.
                    //In this case, the start time is specified as a few minutes in the past, to mitigate clock skew.
                    //The shared access signature will be valid immediately.
                    SharedAccessBlobPolicy sasConstraints = new SharedAccessBlobPolicy();

                    sasConstraints.SharedAccessStartTime = DateTimeOffset.UtcNow.AddMinutes(-5);

                    sasConstraints.SharedAccessExpiryTime = DateTimeOffset.UtcNow.AddHours(24);

                    sasConstraints.Permissions = SharedAccessBlobPermissions.Read;

                    //Generate the shared access signature on the blob, setting the constraints directly on the signature.
                    string sasBlobToken = blob.GetSharedAccessSignature(sasConstraints);

                    //Return the URI string for the container, including the SAS token.
                    thumbnailUrls.Add(blob.Uri + sasBlobToken);

                }

                //Get the continuation token.
                continuationToken = resultSegment.ContinuationToken;
            }

            while (continuationToken != null);

            return await Task.FromResult(thumbnailUrls);
        }
    }

    public enum ContainerNames
    {
        thumbnailcontainer,
        previewcontainer,
        maincontainer,
        internalcontainer
    }
}
