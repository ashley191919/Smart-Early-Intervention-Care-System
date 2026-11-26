using EarlyInterventionCare.Api.DTOs.Exports;

namespace EarlyInterventionCare.Api.Services.Exports;

/// <summary>In-memory workbook generation only. Caller owns authorization and data retrieval.</summary>
public interface IExcelExportService
{
    QuestionnaireExcelFile Export(QuestionnaireExportDocument document);
}

public sealed class QuestionnaireExportException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}
