using System.Runtime.InteropServices;
using System.Text;
using RFIDAPI.Models;

namespace RFIDAPI.Helpers;

public static class UhfApi
{
    [DllImport("UHFAPI.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern int TCPConnect(StringBuilder ip, uint hostport);

    [DllImport("UHFAPI.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern int LinkGetSelected();

    [DllImport("UHFAPI.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern int LinkSelect(int id);

    [DllImport("UHFAPI.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern int UHF_GetReceived_EX(ref int uLenUii, byte[] uUii);

    [DllImport("UHFAPI.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern int UHFInventory();

    [DllImport("UHFAPI.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern int UHFSetPower(byte saveflag, byte uPower);

    [DllImport("UHFAPI.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern int UHFGetPower(out byte uPower);

    [DllImport("UHFAPI.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern int UHFSetANT(byte saveflag, byte[] status);

    [DllImport("UHFAPI.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern int UHFGetANT(byte[] status);

    [DllImport("UHFAPI.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern int UHFSetFilter(byte saveflag, byte bank, int startaddr, int datalen, byte[] databuf);

    [DllImport("UHFAPI.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern int UHFSetEPCTIDUSERMode(byte saveflag, byte memory, byte address, byte length);

    [DllImport("UHFAPI.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern int UHFStopGet();

    [DllImport("UHFAPI.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern void TCPDisconnect();

    [DllImport("UHFAPI.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern int UHFWriteData(byte[] uAccessPwd, byte FilterBank, int FilterStartaddr, int FilterLen, byte[]? FilterData, byte uBank, int uPtr, byte uCnt, byte[] uDatabuf);

    [DllImport("UHFAPI.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern int UHFReadData(byte[] uAccessPwd,
     byte FilterBank,
     int FilterStartaddr,
     int FilterLen,
     byte[]? FilterData,
     byte uBank,
     int uPtr,
     int uCnt,
     byte[] uReadDatabuf,
     ref int uReadDataLen);

    internal static Task<T> RunExclusiveAsync<T>(Func<Task<T>> operation)
    {
        return UhfApiGate.RunExclusiveAsync(operation);
    }

    internal static T RunExclusive<T>(Func<T> operation)
    {
        return UhfApiGate.RunExclusive(operation);
    }

    internal static Task<T> RunOnReaderAsync<T>(
        int linkId,
        Func<int, bool> selectLink,
        Func<Task<T>> operation,
        T selectionFailed)
    {
        return UhfApiGate.RunOnReaderAsync(linkId, selectLink, operation, selectionFailed);
    }

    internal static T RunOnReader<T>(int linkId, Func<int, bool> selectLink, Func<T> operation, T selectionFailed)
    {
        return UhfApiGate.RunOnReader(linkId, selectLink, operation, selectionFailed);
    }

    public static bool TryConnectReader(string ip, uint port, out int linkId)
    {
        var result = UhfApiGate.RunExclusive(() =>
        {
            var address = new StringBuilder(ip);
            if (TCPConnect(address, port) != 0)
            {
                return (Connected: false, LinkId: -1);
            }

            int selectedLinkId = LinkGetSelected();
            if (selectedLinkId >= 0)
            {
                return (Connected: true, LinkId: selectedLinkId);
            }

            TCPDisconnect();
            return (Connected: false, LinkId: -1);
        });

        linkId = result.LinkId;
        return result.Connected;
    }

    public static int GetSelectedLink()
    {
        return LinkGetSelected();
    }

    public static bool SelectLink(int linkId)
    {
        return LinkSelect(linkId) == 0;
    }

    public static bool StartInventory()
    {
        return UHFInventory() == 0;
    }

    public static bool SetPower(byte power, bool save = false)
    {
        return UHFSetPower(save ? (byte)1 : (byte)0, power) == 0;
    }

    public static bool TryGetPower(out byte power)
    {
        return UHFGetPower(out power) == 0;
    }

    public static bool GetPower(out byte power)
    {
        return TryGetPower(out power);
    }

    public static int[]? GetEnabledAntennas()
    {
        return TryGetEnabledAntennas(out var antennas) ? antennas : null;
    }

    public static bool TryGetEnabledAntennas(out int[] antennas)
    {
        var status = new byte[2];
        if (UHFGetANT(status) != 0)
        {
            antennas = [];
            return false;
        }

        ushort mask = (ushort)((status[0] << 8) | status[1]);
        antennas = Enumerable.Range(1, 16)
            .Where(antenna => (mask & (1 << (antenna - 1))) != 0)
            .ToArray();
        return true;
    }

    public static bool SetEnabledAntennas(int[] antennas, bool save = false)
    {
        ushort mask = 0;
        foreach (var antenna in antennas)
        {
            mask |= (ushort)(1 << (antenna - 1));
        }

        byte[] status = [(byte)(mask >> 8), (byte)(mask & 0xFF)];
        return UHFSetANT(save ? (byte)1 : (byte)0, status) == 0;
    }

    public static bool ClearFilter(byte bank)
    {
        return UHFSetFilter(0, bank, 0, 0, []) == 0;
    }

    public static bool EnableEpcTidInventory()
    {
        // memory 0x01 enables EPC + TID; saveflag 0 keeps this as a runtime setting.
        return UHFSetEPCTIDUSERMode(0, 0x01, 0, 0) == 0;
    }

    public static bool StopInventory()
    {
        return UHFStopGet() == 0;
    }

    public static bool ReadTagFromBuffer(ref int len, ref byte[] data)
    {
        return UHF_GetReceived_EX(ref len, data) == 0;
    }

    public static UhfTagInfo? ReadTagFromBuffer()
    {
        int uLen = 0;
        byte[] bufData = new byte[256];
        if (ReadTagFromBuffer(ref uLen, ref bufData))
        {
            string epc_data = string.Empty;
            string tid_data = string.Empty;
            string rssi_data = string.Empty;
            string ant_data = string.Empty;
            string user_data = string.Empty;

            int uii_len = bufData[0];
            int tid_leng = bufData[uii_len + 1];
            int tid_idex = uii_len + 2;
            int rssi_index = 1 + uii_len + 1 + tid_leng;
            int ant_index = rssi_index + 2;

            string strData = BitConverter.ToString(bufData, 0, uLen).Replace("-", "");
            epc_data = strData.Substring(6, uii_len * 2 - 4);

            if (tid_leng > 12)
            {
                tid_data = strData.Substring(tid_idex * 2, 24);
                user_data = strData.Substring(tid_idex * 2 + 24, (tid_leng - 12) * 2);
            }
            else
            {
                tid_data = strData.Substring(tid_idex * 2, tid_leng * 2);
                if (tid_data.Length < 8)
                {
                    tid_data = "";
                }
            }

            string temp = strData.Substring(rssi_index * 2, 4);
            int rssiTemp = Convert.ToInt32(temp, 16) - 65535;
            rssi_data = ((float)rssiTemp / 10.0).ToString();
            if (!rssi_data.Contains("."))
            {
                rssi_data = rssi_data + ".0";
            }
            ant_data = Convert.ToInt32((strData.Substring(ant_index * 2, 2)), 16).ToString();

            return new UhfTagInfo
            {
                Epc = epc_data,
                Tid = tid_data,
                Rssi = rssi_data,
                Ant = ant_data,
                User = user_data
            };
        }

        return null;
    }

    public static void TcpDisconnect()
    {
        TCPDisconnect();
    }

    public static bool WriteData(byte[] uAccessPwd, byte FilterBank, int FilterStartaddr, int FilterLen, byte[]? FilterData, byte uBank, int uPtr, byte uCnt, byte[] uDatabuf)
    {
        return UHFWriteData(uAccessPwd, FilterBank, FilterStartaddr, FilterLen, FilterData, uBank, uPtr, uCnt, uDatabuf) == 0;
    }

    public static string ReadData(byte[] uAccessPwd, byte FilterBank, int FilterStartaddr, int FilterLen, byte[]? FilterData, byte uBank, int uPtr, int uCnt)
    {
        try
        {
            byte[] uReadDatabuf = new byte[2048];
            int uReadDataLen = 0;

            int result = UHFReadData(uAccessPwd, FilterBank, FilterStartaddr, FilterLen, FilterData, uBank, uPtr, uCnt, uReadDatabuf, ref uReadDataLen);
            if (result == 0)
            {
                return DataConvert.ByteArrayToHexString(uReadDatabuf, uReadDataLen);
            }
        }
        catch (DllNotFoundException)
        {
            // The native reader library is optional on development machines.
            return string.Empty;
        }

        return string.Empty;
    }
}
