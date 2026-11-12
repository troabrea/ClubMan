namespace ClubMan.Shared.Model;

public class CobroAplicacionParaERP
{
    public long Id { get; set; }
    public long CobroParaERPId { get; set; }
    public string InvoiceNumber { get; set; }
    public decimal Amount { get; set; }
}
