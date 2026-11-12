namespace ValuePulse.Backend.Models.API.Products
{
    /// <summary>
    /// Represents the payload for updating an existing product.
    /// The structure is typically identical to the create payload.
    /// The specific product to update would be identified by an ID in the URL route (e.g., /products/{id}).
    /// </summary>

    public abstract class ProductUpdatePayload : ProductCreatePayload { }
    public class ProductAssetUpdatePayload : ProductAssetCreatePayload { }
    public class ProductThreeSixtyUpdatePayload : ProductThreeSixtyCreatePayload { }



}
