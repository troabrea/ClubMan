using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace ClubMan.Shared.Model;

[Table("vw_RegisteredPayments")]
public class CobroSync
{
    [Key]
    public long Seq { get; set; }
    public DateTime Fecha { get; set; }
    public String Fuente { get; set; }
    [Column("SocioId")]
    public String Carnet { get; set; }
    [Column("SocioNombre")]
    public String Nombre { get; set; }
    public Decimal Pagado { get; set; }
    public String Estatus { get; set; }
    public String ReferenciaERP { get; set; }
    public String ReferenciaBanco { get; set; }
    
}