using ClubMan.Shared.Model;

namespace ClubMan.Shared.Dto;

public class VisitaReportDto
{
    public int Ano { get; set; }
    public int Mes { get; set; }
    public List<VisitasSocio> VisitasSocios { get; set; } = new();
    public List<VisitasInvitado> VisitasInvitados { get; set; } = new();
    public List<VisitaManual> VisitasManuales { get; set; } = new();
}

public class VisitaRecord
{
    public int Ano { get; set; }
    public int Mes { get; set; }
    public int Cantidad { get; set;}
    public string Tipo { get; set; }
    public string Identidad { get; set; }
    public string Nombre { get; set; }
}