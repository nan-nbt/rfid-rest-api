using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RFIDAPI.Configurations;
using RFIDAPI.Constants;
using RFIDAPI.Helpers;
using RFIDAPI.Managers;
using RFIDAPI.Models;
using RFIDAPI.Services;

namespace RFIDAPI.Controllers;

/**
 * UhfController
 * RBAC (Role Based Access Control) Integration
 * @required {Authorization, Client Custom Role}
 * - Authorization: Bearer - OAuth2.0
 * - Client Custom Role: default-roles-service
 */
[ApiController]
[Route("api/uhf")]
[Authorize(Roles = "default-roles-service")]
public class UhfController : ControllerBase
{
    private readonly IDbContextFactory<AppDbContext> _factory;
    private readonly RfidConnectionManager _connectionManager;

    /**
     * Constructor
     * @param {IDbContextFactory<AppDbContext> factory, RfidConnectionManager connectionManager}
     */
    public UhfController(IDbContextFactory<AppDbContext> factory, RfidConnectionManager connectionManager)
    {
        _factory = factory;
        _connectionManager = connectionManager;
    }

    private IActionResult OkResponse<T>(T data)
    {
        return StatusCode(StatusCodes.Status200OK, ApiResponse.Ok(data));
    }

    private IActionResult CreatedResponse<T>(T data)
    {
        return StatusCode(StatusCodes.Status201Created, ApiResponse.Success(StatusCodes.Status201Created, data));
    }

    private IActionResult ErrorResponse(int statusCode, string errorMessage)
    {
        return StatusCode(statusCode, ApiResponse.Error(statusCode, errorMessage));
    }

    /**
     * RFID main method
     * @function {connect, disconnect, power, inventory, write, mask, unmask, designate}
     */
    [HttpGet("connect")]
    public IActionResult Connect([FromQuery] string ip, [FromQuery] uint port)
    {
        string clientIp = HttpContext.Connection.RemoteIpAddress?.ToString() ?? string.Empty;

        if (string.IsNullOrEmpty(clientIp))
        {
            return ErrorResponse(StatusCodes.Status400BadRequest, ConnectionStatus.UNABLE_IDENTIFY_CLIENT);
        }

        if (_connectionManager.IsClientConnected(clientIp))
        {
            return ErrorResponse(StatusCodes.Status400BadRequest, ConnectionStatus.CLIENT_ALREADY_CONNECT);
        }

        if (_connectionManager.IsDeviceInUse(ip, port))
        {
            return ErrorResponse(StatusCodes.Status400BadRequest, ConnectionStatus.IN_USE);
        }

        var service = new UhfService(_factory);

        var result = service.Connect(ip, port);

        if (!result)
        {
            return ErrorResponse(StatusCodes.Status502BadGateway, $"{ConnectionStatus.CAN_NOT_CONNECT} {ip}:{port}");
        }

        string connectionId = Guid.NewGuid().ToString();
        var connection = new RfidConnection
        {
            ConnectionId = connectionId,
            ClientIp = clientIp,
            DeviceIp = ip,
            DevicePort = port,
            ConnectedAt = DateTime.Now,
            LastActivity = DateTime.Now,
            Service = service
        };

        _connectionManager.AddConnection(connection);

        return OkResponse(new DeviceConnectionData
        {
            DeviceAddress = $"{ip}:{port}",
            ConnectionId = connectionId,
            Message = ConnectionStatus.CONNECTED
        });
    }

    [HttpGet("disconnect")]
    public IActionResult Disconnect([FromQuery] string connectionId)
    {
        var connection = _connectionManager.GetConnection(connectionId);

        if (connection == null)
        {
            return ErrorResponse(StatusCodes.Status404NotFound, $"The connection_id {connectionId} not found.");
        }

        string deviceAddress = $"{connection.DeviceIp}:{connection.DevicePort}";

        var result = connection.Service.Disconnect(
            connection.DeviceIp,
            connection.DevicePort);

        _connectionManager.RemoveConnection(connectionId);

        if (!result)
        {
            return ErrorResponse(StatusCodes.Status502BadGateway, ConnectionStatus.CAN_NOT_DISCONNECT);
        }

        return OkResponse(new DeviceConnectionData
        {
            DeviceAddress = deviceAddress,
            ConnectionId = null,
            Message = ConnectionStatus.DISCONNECTED
        });
    }

    [HttpGet("power")]
    public IActionResult GetPower([FromQuery] string connectionId)
    {
        var connection = _connectionManager.GetConnection(connectionId);

        if (connection == null)
        {
            return ErrorResponse(StatusCodes.Status404NotFound, $"The connection_id {connectionId} not found.");
        }

        var power = connection.Service.GetPower();
        if (power is null)
        {
            return ErrorResponse(StatusCodes.Status502BadGateway, "Failed to read reader power.");
        }

        return OkResponse(new PowerData
        {
            Power = power.Value,
            Message = "Read reader power successful"
        });
    }

    [HttpPost("power")]
    public IActionResult Power([FromQuery] string connectionId, [FromQuery] int power, [FromQuery] bool save = false)
    {
        var connection = _connectionManager.GetConnection(connectionId);

        if (connection == null)
        {
            return ErrorResponse(StatusCodes.Status404NotFound, $"The connection_id {connectionId} not found.");
        }

        if (power is < byte.MinValue or > byte.MaxValue)
        {
            return ErrorResponse(StatusCodes.Status400BadRequest, "Power must be between 0 and 255.");
        }

        if (!connection.Service.SetPower((byte)power, save))
        {
            return ErrorResponse(StatusCodes.Status502BadGateway, "Failed to set reader power.");
        }

        return OkResponse(new PowerData
        {
            Power = power,
            Message = "Set reader power successful"
        });
    }

    [HttpGet("antenna")]
    public IActionResult GetAntennas([FromQuery] string connectionId)
    {
        var connection = _connectionManager.GetConnection(connectionId);
        if (connection == null)
        {
            return ErrorResponse(StatusCodes.Status404NotFound, $"The connection_id {connectionId} not found.");
        }

        var antennas = connection.Service.GetEnabledAntennas();
        if (antennas is null)
        {
            return ErrorResponse(StatusCodes.Status502BadGateway, "Failed to read reader antenna status.");
        }

        return OkResponse(new AntennaData
        {
            Antennas = antennas,
            Message = "Read reader antenna status successful"
        });
    }

    [HttpPost("antenna")]
    public IActionResult SetAntennas(
        [FromQuery] string connectionId,
        [FromQuery] int[] antennas = null!,
        [FromQuery] bool save = false)
    {
        var connection = _connectionManager.GetConnection(connectionId);
        if (connection == null)
        {
            return ErrorResponse(StatusCodes.Status404NotFound, $"The connection_id {connectionId} not found.");
        }

        if (antennas is null)
        {
            antennas = [];
        }

        if (antennas.Length > 16 || antennas.Any(antenna => antenna is < 1 or > 16) || antennas.Distinct().Count() != antennas.Length)
        {
            return ErrorResponse(StatusCodes.Status400BadRequest, "Antennas must be unique antenna numbers between 1 and 16.");
        }

        if (!connection.Service.SetEnabledAntennas(antennas, save))
        {
            return ErrorResponse(StatusCodes.Status502BadGateway, "Failed to set reader antenna status.");
        }

        return OkResponse(new AntennaData
        {
            Antennas = antennas,
            Message = "Set reader antenna status successful"
        });
    }

    [HttpGet("inventory")]
    public async Task<IActionResult> Inventory([FromQuery] string connectionId)
    {
        var connection = _connectionManager.GetConnection(connectionId);

        if (connection == null)
        {
            return ErrorResponse(StatusCodes.Status404NotFound, $"The connection_id {connectionId} not found.");
        }

        var tags = await connection.Service.Inventory();
        if (tags is null)
        {
            return ErrorResponse(StatusCodes.Status502BadGateway, "Failed to start inventory scan.");
        }

        return OkResponse(tags);
    }

    [HttpPost("write")]
    public async Task<IActionResult> Write([FromQuery] string connectionId, [FromQuery] string epcCode)
    {
        var connection = _connectionManager.GetConnection(connectionId);

        if (connection == null)
        {
            return ErrorResponse(StatusCodes.Status404NotFound, $"The connection_id {connectionId} not found.");
        }

        var normalizedEpc = epcCode.Replace(" ", string.Empty, StringComparison.Ordinal);

        if (normalizedEpc.Length != 24 || !StringUtils.IsHexNumber(normalizedEpc))
        {
            return ErrorResponse(StatusCodes.Status400BadRequest, Common.EPC_NOT_VALID);
        }

        var result = await connection.Service.WriteEpcWithActiveMask(normalizedEpc);

        if (!result)
        {
            return ErrorResponse(StatusCodes.Status502BadGateway, Common.TAG_WRITE_FAILED);
        }

        return OkResponse(new TagOperationData
        {
            Epc = normalizedEpc.ToUpperInvariant(),
            Message = "Tag write successful"
        });
    }

    [HttpPost("mask")]
    public IActionResult Mask(
        [FromQuery] string connectionId,
        [FromQuery] int bank,
        [FromQuery] int startAddress,
        [FromQuery] string data)
    {
        var connection = _connectionManager.GetConnection(connectionId);

        if (connection == null)
        {
            return ErrorResponse(StatusCodes.Status404NotFound, $"The connection_id {connectionId} not found.");
        }

        var maskData = DataConvert.HexStringToByteArray(data);
        if (bank is < 1 or > 3 || startAddress < 0 || startAddress > int.MaxValue / 8 ||
            maskData.Length == 0 || maskData.Length > int.MaxValue / 8)
        {
            return ErrorResponse(StatusCodes.Status400BadRequest, "Bank must be 1 (EPC), 2 (TID), or 3 (USER); startAddress must be non-negative and the byte offset and data length must convert to bit counts; data must be valid hex.");
        }

        if (!connection.Service.SetMask((byte)bank, startAddress, maskData))
        {
            return ErrorResponse(StatusCodes.Status502BadGateway, "Failed to set tag mask.");
        }

        return OkResponse(new MaskData
        {
            MemoryBank = bank,
            MatchBytes = Convert.ToHexString(maskData),
            Message = "Tag mask successful"
        });
    }

    [HttpPost("unmask")]
    public IActionResult Unmask([FromQuery] string connectionId, [FromQuery] int bank = 1)
    {
        var connection = _connectionManager.GetConnection(connectionId);

        if (connection == null)
        {
            return ErrorResponse(StatusCodes.Status404NotFound, $"The connection_id {connectionId} not found.");
        }

        if (bank is < 1 or > 3)
        {
            return ErrorResponse(StatusCodes.Status400BadRequest, "Bank must be 1 (EPC), 2 (TID), or 3 (USER).");
        }

        if (!connection.Service.Unmask((byte)bank))
        {
            return ErrorResponse(StatusCodes.Status502BadGateway, "Failed to clear tag mask.");
        }

        return OkResponse(new UnmaskData
        {
            MemoryBank = bank,
            Message = "Tag mask clear successful"
        });
    }

    [HttpPost("designate")]
    public IActionResult Designate([FromQuery] string connectionId, [FromQuery] string epcCode)
    {
        var connection = _connectionManager.GetConnection(connectionId);

        if (connection == null)
        {
            return ErrorResponse(StatusCodes.Status404NotFound, $"The connection_id {connectionId} not found.");
        }

        var normalizedEpc = epcCode.Replace(" ", string.Empty, StringComparison.Ordinal);
        if (normalizedEpc.Length != 24 || !StringUtils.IsHexNumber(normalizedEpc))
        {
            return ErrorResponse(StatusCodes.Status400BadRequest, Common.EPC_NOT_VALID);
        }

        if (!connection.Service.Designate(normalizedEpc))
        {
            return ErrorResponse(StatusCodes.Status502BadGateway, "Failed to designate EPC tag.");
        }

        return OkResponse(new MaskData
        {
            MemoryBank = 1,
            MatchBytes = normalizedEpc.ToUpperInvariant(),
            Message = "Tag designate successful"
        });
    }

    /**
     * RFID custom method
     * @function {production-scan, warehouse-stock-in, warehouse-stock-out}
     */
    [HttpPost("production-scan")]
    public async Task<IActionResult> ProductionScan([FromQuery] string connectionId, [FromQuery] string barcode)
    {
        var connection = _connectionManager.GetConnection(connectionId);

        if (connection == null)
        {
            return ErrorResponse(StatusCodes.Status404NotFound, $"The connection_id {connectionId} not found.");
        }

        string hexEpc = await connection.Service.ReadSingleEPC();
        string epc = hexEpc.Replace(" ", string.Empty, StringComparison.Ordinal);

        if (string.IsNullOrEmpty(epc))
        {
            return ErrorResponse(StatusCodes.Status404NotFound, Common.TAG_NOT_FOUND);
        }

        if (!string.Equals(epc, "000000000000000000000000", StringComparison.OrdinalIgnoreCase))
        {
            var expectedBlankEpc = StringUtils.FormatEpcWithSpaces("000000000000000000000000");
            return ErrorResponse(StatusCodes.Status404NotFound, $"EPC code not valid. Required EPC code {expectedBlankEpc}");
        }

        var sampleBarcode = await connection.Service.FindBarcode(barcode);

        if (string.IsNullOrEmpty(sampleBarcode.barcode))
        {
            return ErrorResponse(StatusCodes.Status404NotFound, $"{barcode} {Common.BARCODE_NOT_EXIST}");
        }

        if (sampleBarcode.prod_mk == "Y")
        {
            return ErrorResponse(StatusCodes.Status404NotFound, $"{sampleBarcode.barcode} {Common.BARCODE_ALREADY_PRODUCTION}");
        }

        var writeEpc = await connection.Service.WriteSingleEPC(sampleBarcode.rfid_code + sampleBarcode.dem_mk);

        if (!writeEpc)
        {
            return ErrorResponse(StatusCodes.Status502BadGateway, Common.TAG_WRITE_FAILED);
        }

        var updateResult = await connection.Service.UpdateSampleBarcodeProdMark(sampleBarcode.barcode);

        if (!updateResult)
        {
            var rollbackEpc = await connection.Service.WriteSingleEPC(sampleBarcode.rfid_code + sampleBarcode.dem_mk);

            if (!rollbackEpc)
            {
                return ErrorResponse(StatusCodes.Status502BadGateway, Common.TAG_ROLLBACK_FAILED);
            }

            return ErrorResponse(StatusCodes.Status500InternalServerError, Common.UPDATE_PROD_FAILED);
        }

        var result = await connection.Service.FindBarcode(barcode);

        if (string.IsNullOrEmpty(result.barcode))
        {
            return ErrorResponse(StatusCodes.Status404NotFound, $"[{barcode}] {Common.BARCODE_NOT_EXIST}");
        }

        return OkResponse(result);
    }

    [HttpPost("warehouse-stock-in")]
    public async Task<IActionResult> WarehouseStockIn([FromQuery] string connectionId)
    {
        var connection = _connectionManager.GetConnection(connectionId);

        if (connection == null)
        {
            return ErrorResponse(StatusCodes.Status404NotFound, $"The connection_id {connectionId} not found.");
        }

        string hexEpc = await connection.Service.ReadSingleEPC();
        string epc = hexEpc.Replace(" ", string.Empty, StringComparison.Ordinal);

        if (string.IsNullOrEmpty(epc) || epc.Length < 20)
        {
            return ErrorResponse(StatusCodes.Status404NotFound, Common.TAG_NOT_FOUND);
        }

        string rfidCode = epc.Substring(0, 20);

        var sampleBarcode = await connection.Service.FindRFIDCode(rfidCode);

        if (string.IsNullOrEmpty(sampleBarcode.rfid_code))
        {
            var formattedEpc = StringUtils.FormatEpcWithSpaces(epc);
            return ErrorResponse(StatusCodes.Status404NotFound, $"{formattedEpc} {Common.TAG_NOT_EXIST}");
        }

        if (sampleBarcode.prod_mk == "N")
        {
            var formattedEpc = StringUtils.FormatEpcWithSpaces(sampleBarcode.rfid_code + sampleBarcode.dem_mk);
            return ErrorResponse(StatusCodes.Status404NotFound, $"{formattedEpc} {Common.TAG_NOT_PRODUCTION}");
        }

        if (sampleBarcode.inout_mk == "A")
        {
            var formattedEpc = StringUtils.FormatEpcWithSpaces(sampleBarcode.rfid_code + sampleBarcode.dem_mk);
            return ErrorResponse(StatusCodes.Status404NotFound, $"{formattedEpc} {Common.TAG_IN_WAREHOUSE}");
        }

        string demMk = "1111";
        string inoutMk = "A";

        var writeEpc = await connection.Service.WriteSingleEPC(sampleBarcode.rfid_code + demMk);

        if (!writeEpc)
        {
            return ErrorResponse(StatusCodes.Status502BadGateway, Common.TAG_WRITE_FAILED);
        }

        var updateResult = await connection.Service.UpdateSampleBarcodeInoutMark(sampleBarcode.rfid_code, demMk, inoutMk);

        if (!updateResult)
        {
            var rollbackEpc = await connection.Service.WriteSingleEPC(sampleBarcode.rfid_code + sampleBarcode.dem_mk);

            if (!rollbackEpc)
            {
                return ErrorResponse(StatusCodes.Status502BadGateway, Common.TAG_ROLLBACK_FAILED);
            }

            return ErrorResponse(StatusCodes.Status500InternalServerError, Common.UPDATE_INOUT_FAILED);
        }

        var result = await connection.Service.FindRFIDCode(rfidCode);

        if (string.IsNullOrEmpty(result.rfid_code))
        {
            var formattedEpc = StringUtils.FormatEpcWithSpaces(rfidCode);
            return ErrorResponse(StatusCodes.Status404NotFound, $"{formattedEpc} {Common.TAG_NOT_EXIST}");
        }

        return OkResponse(result);
    }

    [HttpPost("warehouse-stock-out")]
    public async Task<IActionResult> WarehouseStockOut([FromQuery] string connectionId)
    {
        var connection = _connectionManager.GetConnection(connectionId);

        if (connection == null)
        {
            return ErrorResponse(StatusCodes.Status404NotFound, $"The connection_id {connectionId} not found.");
        }

        string hexEpc = await connection.Service.ReadSingleEPC();
        string epc = hexEpc.Replace(" ", string.Empty, StringComparison.Ordinal);

        if (string.IsNullOrEmpty(epc) || epc.Length < 20)
        {
            return ErrorResponse(StatusCodes.Status404NotFound, Common.TAG_NOT_FOUND);
        }

        string rfidCode = epc.Substring(0, 20);

        var sampleBarcode = await connection.Service.FindRFIDCode(rfidCode);

        if (string.IsNullOrEmpty(sampleBarcode.rfid_code))
        {
            var formattedEpc = StringUtils.FormatEpcWithSpaces(epc);
            return ErrorResponse(StatusCodes.Status404NotFound, $"{formattedEpc} {Common.TAG_NOT_EXIST}");
        }

        if (sampleBarcode.prod_mk == "N")
        {
            var formattedEpc = StringUtils.FormatEpcWithSpaces(sampleBarcode.rfid_code + sampleBarcode.dem_mk);
            return ErrorResponse(StatusCodes.Status404NotFound, $"{formattedEpc} {Common.TAG_NOT_PRODUCTION}");
        }

        if (string.IsNullOrEmpty(sampleBarcode.inout_mk))
        {
            var formattedEpc = StringUtils.FormatEpcWithSpaces(sampleBarcode.rfid_code + sampleBarcode.dem_mk);
            return ErrorResponse(StatusCodes.Status404NotFound, $"{formattedEpc} {Common.TAG_NOT_IN_WAREHOUSE}");
        }

        if (sampleBarcode.inout_mk == "B")
        {
            var formattedEpc = StringUtils.FormatEpcWithSpaces(sampleBarcode.rfid_code + sampleBarcode.dem_mk);
            return ErrorResponse(StatusCodes.Status404NotFound, $"{formattedEpc} {Common.TAG_OUT_WAREHOUSE}");
        }

        string demMk = "0000";
        string inoutMk = "B";

        var writeEpc = await connection.Service.WriteSingleEPC(sampleBarcode.rfid_code + demMk);

        if (!writeEpc)
        {
            return ErrorResponse(StatusCodes.Status502BadGateway, Common.TAG_WRITE_FAILED);
        }

        var updateResult = await connection.Service.UpdateSampleBarcodeInoutMark(sampleBarcode.rfid_code, demMk, inoutMk);

        if (!updateResult)
        {
            var rollbackEpc = await connection.Service.WriteSingleEPC(sampleBarcode.rfid_code + sampleBarcode.dem_mk);

            if (!rollbackEpc)
            {
                return ErrorResponse(StatusCodes.Status502BadGateway, Common.TAG_ROLLBACK_FAILED);
            }

            return ErrorResponse(StatusCodes.Status500InternalServerError, Common.UPDATE_INOUT_FAILED);
        }

        var result = await connection.Service.FindRFIDCode(rfidCode);

        if (string.IsNullOrEmpty(result.rfid_code))
        {
            var formattedEpc = StringUtils.FormatEpcWithSpaces(rfidCode);
            return ErrorResponse(StatusCodes.Status404NotFound, $"{formattedEpc} {Common.TAG_NOT_EXIST}");
        }

        return OkResponse(result);
    }

    /**
     * database management method
     * @function {CRUD}
     */
    [HttpGet("sample-barcode")]
    public async Task<IActionResult> GetSampleBarcodes()
    {
        await using var db = await _factory.CreateDbContextAsync();
        var rows = await db.SampleBarcodes
            .AsNoTracking()
            .OrderBy(x => x.id)
            .ToListAsync();

        return OkResponse(rows);
    }

    [HttpPost("sample-barcode")]
    public async Task<IActionResult> CreateSampleBarcode([FromBody] SampleBarcode sampleBarcode)
    {
        if (string.IsNullOrWhiteSpace(sampleBarcode.barcode) ||
            string.IsNullOrWhiteSpace(sampleBarcode.rfid_code) ||
            string.IsNullOrWhiteSpace(sampleBarcode.dem_mk) ||
            string.IsNullOrWhiteSpace(sampleBarcode.prod_mk))
        {
            return ErrorResponse(StatusCodes.Status400BadRequest, "Barcode, RFID code, DEM mark, and production mark are required.");
        }

        await using var db = await _factory.CreateDbContextAsync();
        if (await db.SampleBarcodes.CountAsync() >= 2)
        {
            return ErrorResponse(StatusCodes.Status409Conflict, "The sample barcode table is limited to a maximum of two records.");
        }

        var created = new SampleBarcode
        {
            barcode = sampleBarcode.barcode.Trim(),
            rfid_code = sampleBarcode.rfid_code.Trim(),
            dem_mk = sampleBarcode.dem_mk.Trim(),
            prod_mk = sampleBarcode.prod_mk.Trim(),
            inout_mk = sampleBarcode.inout_mk?.Trim()
        };
        db.SampleBarcodes.Add(created);
        await db.SaveChangesAsync();

        return CreatedResponse(created);
    }

    [HttpPut("sample-barcode/{id:int}")]
    public async Task<IActionResult> UpdateSampleBarcode(int id, [FromBody] SampleBarcode sampleBarcode)
    {
        if (string.IsNullOrWhiteSpace(sampleBarcode.barcode) ||
            string.IsNullOrWhiteSpace(sampleBarcode.rfid_code) ||
            string.IsNullOrWhiteSpace(sampleBarcode.dem_mk) ||
            string.IsNullOrWhiteSpace(sampleBarcode.prod_mk))
        {
            return ErrorResponse(StatusCodes.Status400BadRequest, "Barcode, RFID code, DEM mark, and production mark are required.");
        }

        await using var db = await _factory.CreateDbContextAsync();
        var existing = await db.SampleBarcodes.FirstOrDefaultAsync(x => x.id == id);
        if (existing == null)
        {
            return ErrorResponse(StatusCodes.Status404NotFound, $"Sample barcode record with ID {id} was not found.");
        }

        existing.barcode = sampleBarcode.barcode.Trim();
        existing.rfid_code = sampleBarcode.rfid_code.Trim();
        existing.dem_mk = sampleBarcode.dem_mk.Trim();
        existing.prod_mk = sampleBarcode.prod_mk.Trim();
        existing.inout_mk = sampleBarcode.inout_mk?.Trim();
        await db.SaveChangesAsync();

        return OkResponse(existing);
    }

    [HttpDelete("sample-barcode/{id:int}")]
    public async Task<IActionResult> DeleteSampleBarcode(int id)
    {
        await using var db = await _factory.CreateDbContextAsync();
        var existing = await db.SampleBarcodes.FirstOrDefaultAsync(x => x.id == id);
        if (existing == null)
        {
            return ErrorResponse(StatusCodes.Status404NotFound, $"Sample barcode record with ID {id} was not found.");
        }

        db.SampleBarcodes.Remove(existing);
        await db.SaveChangesAsync();
        return NoContent();
    }
}
