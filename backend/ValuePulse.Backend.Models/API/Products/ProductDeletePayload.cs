namespace ValuePulse.Backend.Models.API.Products
{
    /// <summary>
    /// Represents the payload for deleting one or more products.
    /// This follows the pattern of Users.Delete and Roles.Delete.
    /// </summary>
    

    public class ProductDeletePayload
    {
        public List<string> Products { get; set; }
    }



}
