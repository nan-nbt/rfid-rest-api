using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using RFIDAPI.Configurations;
using RFIDAPI.Helpers;
using RFIDAPI.Models;

namespace RFIDAPI.Services;

public class UhfService
{
    private readonly IDbContextFactory<AppDbContext> _factory;
    private bool _isConnected;
    private int _linkId = -1;
    private (byte Bank, int StartAddress, byte[] Data)? _tagMask;

    public UhfService(IDbContextFactory<AppDbContext> factory)
    {
        _factory = factory;
    }

    public bool Connect(string ip, uint port)
    {
        var connectedLinkId = -1;
        var connected = UhfApi.TryConnectReader(ip, port, out connectedLinkId);
        if (!connected)
        {
            return false;
        }

        _linkId = connectedLinkId;
        _isConnected = true;
        return true;
    }

    public bool Disconnect(string ip, uint port)
    {
        if (!_isConnected)
        {
            return false;
        }

        var disconnected = UhfApi.RunOnReader(_linkId, UhfApi.SelectLink, () =>
        {
            UhfApi.TcpDisconnect();
            return true;
        }, false);

        if (disconnected)
        {
            _isConnected = false;
            _linkId = -1;
        }

        return disconnected;
    }

    public byte? GetPower()
    {
        return UhfApi.RunOnReader(_linkId, UhfApi.SelectLink,
            () => UhfApi.TryGetPower(out var power) ? power : (byte?)null, null);
    }

    public bool SetPower(byte power, bool save = false)
    {
        return UhfApi.RunOnReader(_linkId, UhfApi.SelectLink, () => UhfApi.SetPower(power, save), false);
    }

    public int[]? GetEnabledAntennas()
    {
        return UhfApi.RunOnReader(_linkId, UhfApi.SelectLink,
            () => UhfApi.TryGetEnabledAntennas(out var antennas) ? antennas : null, null);
    }

    public bool SetEnabledAntennas(int[] antennas, bool save = false)
    {
        return UhfApi.RunOnReader(_linkId, UhfApi.SelectLink,
            () => UhfApi.SetEnabledAntennas(antennas, save), false);
    }

    public bool SetMask(byte bank, int startAddress, byte[] data)
    {
        var updated = UhfApi.RunOnReader(_linkId, UhfApi.SelectLink, () =>
        {
            if (!ClearReaderFilters())
            {
                return false;
            }

            _tagMask = (bank, startAddress, data.ToArray());
            return true;
        }, false);

        return updated;
    }

    public bool Unmask(byte bank)
    {
        return UhfApi.RunOnReader(_linkId, UhfApi.SelectLink, () =>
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
        }, false);
    }

    public bool Designate(string epcCode)
    {
        var epcData = DataConvert.HexStringToByteArray(epcCode);
        // EPC data begins after the CRC and PC words in the EPC memory bank.
        return epcData.Length > 0 && SetMask(1, 4, epcData);
    }

    public Task<List<UhfTagInfo>?> Inventory(int durationMs = 500)
    {
        return UhfApi.RunOnReaderAsync<List<UhfTagInfo>?>(_linkId, UhfApi.SelectLink, async () =>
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
                var stopwatch = Stopwatch.StartNew();
                while (stopwatch.ElapsedMilliseconds < durationMs)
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
        }, null);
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

    public Task<string> ReadSingleEPC()
    {
        return UhfApi.RunOnReaderAsync(_linkId, UhfApi.SelectLink, () =>
        {
            const string tagAccessCode = "00000000";
            byte[] accessCodeBytes = DataConvert.HexStringToByteArray(tagAccessCode);
            string result = UhfApi.ReadData(accessCodeBytes, 1, 32, 0, null, 1, 2, 6);
            return Task.FromResult(result);
        }, string.Empty);
    }

    public Task<bool> WriteSingleEPC(string epc)
    {
        return UhfApi.RunOnReaderAsync(_linkId, UhfApi.SelectLink,
            () => Task.FromResult(WriteEPC(epc, null)), false);
    }

    public Task<bool> WriteEpcWithActiveMask(string epc)
    {
        return UhfApi.RunOnReaderAsync(_linkId, UhfApi.SelectLink, () =>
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
        }, false);
    }

    private static bool WriteEPC(
        string epc,
        (byte Bank, int StartBit, int LengthBits, byte[] Data)? selector)
    {
        const string tagAccessCode = "00000000";
        byte[] accessCodeBytes = DataConvert.HexStringToByteArray(tagAccessCode);
        byte[] epcBytes = DataConvert.HexStringToByteArray(epc);

        return UhfApi.WriteData(
            accessCodeBytes,
            selector?.Bank ?? 1,
            selector?.StartBit ?? 32,
            selector?.LengthBits ?? 0,
            selector?.Data,
            1,
            2,
            (byte)(epcBytes.Length / 2),
            epcBytes);
    }

    public async Task<SampleBarcode> FindBarcode(string barcode)
    {
        using var _db = _factory.CreateDbContext();
        var sampleBarcode = await _db.SampleBarcodes.FirstOrDefaultAsync(x => x.barcode == barcode);

        return sampleBarcode ?? new SampleBarcode();
    }

    public async Task<SampleBarcode> FindRFIDCode(string rfidCode)
    {
        using var _db = _factory.CreateDbContext();
        var sampleBarcode = await _db.SampleBarcodes.FirstOrDefaultAsync(x => x.rfid_code == rfidCode);

        return sampleBarcode ?? new SampleBarcode();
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
        return await _db.SaveChangesAsync() > 0;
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
        return await _db.SaveChangesAsync() > 0;
    }
}
