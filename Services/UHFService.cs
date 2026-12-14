using Microsoft.EntityFrameworkCore;
using RFIDAPI.Configurations;
using RFIDAPI.Helpers;
using RFIDAPI.Models;

namespace RFIDAPI.Services;

public class UhfService
{
    private readonly IDbContextFactory<AppDbContext> _factory;
    private bool _isConnected;
    private (byte Bank, int StartAddress, byte[] Data)? _tagMask;

    /*
     * Constructor
     */
    public UhfService(IDbContextFactory<AppDbContext> factory)
    {
        _factory = factory;
    }

    /*
     * RFID main method
     * @function {Connect, Disconnect, ReadSingleEpc, WriteSingleEpc, FindBarcode, UpdateSampleBarcodeProdMark}
     */
    public bool Connect(string ip, uint port)
    {
        var connect = UhfApi.TcpConnect(ip, port);
        if (connect)
        {
            _isConnected = true;
            return true;
        }

        return false;
    }

    public bool Disconnect(string ip, uint port)
    {
        if (_isConnected)
        {
            UhfApi.TcpDisconnect();

            _isConnected = false;

            return true;
        }

        return false;
    }

    public static bool SetPower(byte power, bool save = false)
    {
        return UhfApi.SetPower(power, save);
    }

    public static byte? GetPower()
    {
        return UhfApi.TryGetPower(out var power) ? power : null;
    }

    public static int[]? GetEnabledAntennas()
    {
        return UhfApi.TryGetEnabledAntennas(out var antennas) ? antennas : null;
    }

    public static bool SetEnabledAntennas(int[] antennas, bool save = false)
    {
        return UhfApi.SetEnabledAntennas(antennas, save);
    }

    public bool SetMask(byte bank, int startAddress, byte[] data)
    {
        if (!ClearReaderFilters())
        {
            return false;
        }

        _tagMask = (bank, startAddress, data.ToArray());
        return true;
    }

    public bool Unmask(byte bank)
    {
        if (!UhfApi.ClearFilter(bank))
        {
            return false;
        }

        if (_tagMask?.Bank == bank)
        {
            _tagMask = null;
        }

        return true;
    }

    public bool Designate(string epcCode)
    {
        var epcData = DataConvert.HexStringToByteArray(epcCode);
        // EPC data begins after the CRC and PC words in the EPC memory bank.
        return epcData.Length > 0 && SetMask(1, 4, epcData);
    }

    public async Task<List<UhfTagInfo>?> Inventory(int durationMs = 500)
    {
        if (!ClearReaderFilters())
        {
            return null;
        }

        if (!UhfApi.EnableEpcTidInventory() || !UhfApi.StartInventory())
        {
            return null;
        }

        var tags = new List<UhfTagInfo>();
        var seenTags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var start = Environment.TickCount;
            while (Environment.TickCount - start < durationMs)
            {
                var info = UhfApi.ReadTagFromBuffer();
                var tagKey = info is null ? string.Empty : $"{info.Epc}|{info.Tid}";
                if (info is not null && seenTags.Add(tagKey))
                {
                    tags.Add(info);
                }

                await Task.Delay(10);
            }
        }
        finally
        {
            UhfApi.StopInventory();
        }

        return _tagMask is null
            ? tags
            : tags.Where(MatchesTagMask).ToList();
    }

    private static bool ClearReaderFilters()
    {
        return UhfApi.ClearFilter(1) &&
               UhfApi.ClearFilter(2) &&
               UhfApi.ClearFilter(3);
    }

    private bool MatchesTagMask(UhfTagInfo tag)
    {
        if (_tagMask is not { } mask)
        {
            return true;
        }

        var bankData = mask.Bank switch
        {
            1 => tag.Epc,
            2 => tag.Tid,
            3 => tag.User,
            _ => string.Empty
        };

        // Inventory EPC values omit the CRC and PC words, which occupy the first 4 bytes.
        var dataOffset = mask.StartAddress - (mask.Bank == 1 ? 4 : 0);
        var hexMask = Convert.ToHexString(mask.Data);
        var charOffset = dataOffset * 2;
        if (dataOffset < 0 || bankData.Length < charOffset + hexMask.Length)
        {
            return false;
        }

        return bankData.AsSpan(charOffset, hexMask.Length)
            .Equals(hexMask.AsSpan(), StringComparison.OrdinalIgnoreCase);
    }

    public static Task<string> ReadSingleEPC()
    {
        string filterData = "";
        const string tagAccessCode = "00000000";

        int filterBank = 1;
        byte[]? filterBuff = string.IsNullOrEmpty(filterData)
            ? null
            : DataConvert.HexStringToByteArray(filterData);
        int filterPtr = 32;
        int filterLen = 0;

        byte[] accessCodeBytes = DataConvert.HexStringToByteArray(tagAccessCode);
        int bank = 1;
        int Ptr = 2;
        int leng = 6;

        string result = UhfApi.ReadData(accessCodeBytes, (byte)filterBank, filterPtr, filterLen, filterBuff, (byte)bank, Ptr, leng);
        if (result != string.Empty)
        {
            return Task.FromResult(result);
        }

        return Task.FromResult(string.Empty);
    }

    public static Task<bool> WriteSingleEPC(string epc)
    {
        return Task.FromResult(WriteEPC(epc, null));
    }

    public Task<bool> WriteEpcWithActiveMask(string epc)
    {
        // UHFWriteData takes filter start and length in bits. The public mask API
        // stores byte offsets, so translate here (EPC byte 4 becomes bit 32).
        (byte Bank, int StartBit, int LengthBits, byte[] Data)? selector = null;
        if (_tagMask is { } mask)
        {
            selector = (
                mask.Bank,
                checked(mask.StartAddress * 8),
                checked(mask.Data.Length * 8),
                mask.Data);
        }

        return Task.FromResult(WriteEPC(epc, selector));
    }

    private static bool WriteEPC(
        string epc,
        (byte Bank, int StartBit, int LengthBits, byte[] Data)? selector)
    {
        const string tagAccessCode = "00000000";
        byte[] accessCodeBytes = DataConvert.HexStringToByteArray(tagAccessCode);
        byte[] epcBytes = DataConvert.HexStringToByteArray(epc);

        var result = UhfApi.WriteData(
            accessCodeBytes,
            selector?.Bank ?? 1,
            selector?.StartBit ?? 32,
            selector?.LengthBits ?? 0,
            selector?.Data,
            1,
            2,
            (byte)(epcBytes.Length / 2),
            epcBytes);

        return result;
    }

    public async Task<SampleBarcode> FindBarcode(string barcode)
    {
        using var _db = _factory.CreateDbContext();
        var sampleBarcode = await _db.SampleBarcodes.FirstOrDefaultAsync(x => x.barcode == barcode);

        if (sampleBarcode == null)
        {
            return new SampleBarcode();
        }

        return sampleBarcode;
    }

    public async Task<SampleBarcode> FindRFIDCode(string rfidCode)
    {
        using var _db = _factory.CreateDbContext();
        var sampleBarcode = await _db.SampleBarcodes.FirstOrDefaultAsync(x => x.rfid_code == rfidCode);

        if (sampleBarcode == null)
        {
            return new SampleBarcode();
        }

        return sampleBarcode;
    }

    public async Task<bool> UpdateSampleBarcodeProdMark(string barcode)
    {
        using var _db = _factory.CreateDbContext();
        var sampleBarcode = await _db.SampleBarcodes.FirstOrDefaultAsync(x => x.barcode == barcode);

        if (sampleBarcode == null)
        {
            return false;
        }

        sampleBarcode.prod_mk = "Y";

        int result = await _db.SaveChangesAsync();
        if (result <= 0)
        {
            return false;
        }

        return true;
    }

    public async Task<bool> UpdateSampleBarcodeInoutMark(string rfidCode, string dem_mk, string inoutMark)
    {
        using var _db = _factory.CreateDbContext();
        var sampleBarcode = await _db.SampleBarcodes.FirstOrDefaultAsync(x => x.rfid_code == rfidCode);

        if (sampleBarcode == null)
        {
            return false;
        }

        sampleBarcode.dem_mk = dem_mk;
        sampleBarcode.inout_mk = inoutMark;

        int result = await _db.SaveChangesAsync();
        if (result <= 0)
        {
            return false;
        }

        return true;
    }
}
