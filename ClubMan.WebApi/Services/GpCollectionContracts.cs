namespace ClubMan.WebApi.Services;

public class CollectionRequest
{
    public string CustomerNumber { get; set; }
    public string DocumentNumber { get; set; }
    public string CollectionDate { get; set; }
    public decimal Amount { get; set; }
    public string BatchId { get; set; }
    public string CheckbookId { get; set; }
    public int ReceiptType { get; set; }
    public string CheckNumber { get; set; }
    public string Description { get; set; }
    public List<CollectionApplicationRequest> Applications { get; set; } = new();
}

public class CollectionApplicationRequest
{
    public string InvoiceNumber { get; set; }
    public decimal Amount { get; set; }
}

public class CollectionResponse
{
    public bool Success { get; set; }
    public string DocumentNumber { get; set; }
    public string Error { get; set; }
    public string DocXML { get; set; }
}
