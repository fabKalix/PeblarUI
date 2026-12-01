namespace PeblarApp;

public record HealthInfo(string? ApiVersion, string? AccessMode);

public record SystemInfo(
    string? ProductPn,
    string? ProductSn,
    string? FirmwareVersion,
    int? WlanSignalStrength,
    int? CellularSignalStrength,
    long? Uptime,
    int? PhaseCount,
    bool? Force1PhaseAllowed,
    List<int>? ActiveErrorCodes,
    List<int>? ActiveWarningCodes);

public record EvInterfaceInfo(
    string? CpState,
    bool? LockState,
    int? ChargeCurrentLimit,
    string? ChargeCurrentLimitSource,
    int? ChargeCurrentLimitActual,
    bool? Force1Phase);

public record MeterInfo(
    int? CurrentPhase1, int? CurrentPhase2, int? CurrentPhase3,
    int? VoltagePhase1, int? VoltagePhase2, int? VoltagePhase3,
    int? PowerPhase1, int? PowerPhase2, int? PowerPhase3,
    int? PowerTotal,
    long? EnergyTotal,
    long? EnergySession);

public class ApiException : Exception
{
    public int StatusCode { get; }
    public ApiException(int statusCode, string message) : base(message) => StatusCode = statusCode;
}
