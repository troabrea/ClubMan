namespace ClubMan.Shared.Model;

public class CobroParaERP
{
    public long Id { get; set; }
    public string CustomerNumber { get; set; }
    public string DocumentNumber { get; set; }
    public DateTime CollectionDate { get; set; }
    public decimal Amount { get; set; }
    public string BatchId { get; set; }
    public string CheckbookId { get; set; }
    public int ReceiptType { get; set; }
    public string CheckNumber { get; set; }
    public string Description { get; set; }
    // 0: pending; 1: integrated; negative values count failed attempts.
    public int ErpStatus { get; set; }
    public string DocXML { get; set; }
    public string ErrorText { get; set; }
    public List<CobroAplicacionParaERP> Applications { get; set; } = new();
}
