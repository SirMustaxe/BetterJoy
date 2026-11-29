using System;
using System.Collections.Generic;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Numerics;
using BetterJoyForCemu.Collections;
using BetterJoyForCemu.Controller;
using Force.Crc32;

namespace BetterJoyForCemu;

internal class UdpServer
{
    private enum MessageType : uint
    {
        DSUC_VersionReq = 0x100000,
        DSUS_VersionRsp = 0x100000,
        DSUC_ListPorts = 0x100001,
        DSUS_PortInfo = 0x100001,
        DSUC_PadDataReq = 0x100002,
        DSUS_PadDataRsp = 0x100002
    }

    private sealed class ClientRequestTimes
    {
        public DateTime AllPadsTime { get; private set; } = DateTime.MinValue;
        public DateTime[] PadIdsTime { get; } = { DateTime.MinValue, DateTime.MinValue, DateTime.MinValue, DateTime.MinValue };
        public Dictionary<PhysicalAddress, DateTime> PadMacsTime { get; } = new();

        public void RequestPadInfo(byte regFlags, byte idToReg, PhysicalAddress macToReg)
        {
            DateTime now = DateTime.UtcNow;
            if (regFlags == 0)
            {
                AllPadsTime = now;
                return;
            }
            if ((regFlags & 1) != 0 && idToReg < PadIdsTime.Length)
            {
                PadIdsTime[idToReg] = now;
            }
            if ((regFlags & 2) != 0 && macToReg != null)
            {
                PadMacsTime[macToReg] = now;
            }
        }
    }

    private Socket udpSock;
    private uint serverId;
    private volatile bool running;
    private readonly byte[] recvBuffer = new byte[1024];
    // All motion-capable controllers (Nintendo + PlayStation), looked up by DSU slot (PadId).
    private readonly Func<IReadOnlyList<IMotionPad>> controllers;
    public MainForm form;
    private const ushort MaxProtocolVersion = 1001;
    private readonly Dictionary<IPEndPoint, ClientRequestTimes> clients = new();

    public bool IsRunning => running;

    public UdpServer(Func<IReadOnlyList<IMotionPad>> padProvider)
    {
        controllers = padProvider;
    }

    private int BeginPacket(byte[] packetBuf, ushort reqProtocolVersion = 1001)
    {
        int idx = 0;
        packetBuf[idx++] = (byte)'D';
        packetBuf[idx++] = (byte)'S';
        packetBuf[idx++] = (byte)'U';
        packetBuf[idx++] = (byte)'S';
        Array.Copy(BitConverter.GetBytes(reqProtocolVersion), 0, packetBuf, idx, 2);
        idx += 2;
        Array.Copy(BitConverter.GetBytes((ushort)(packetBuf.Length - 16)), 0, packetBuf, idx, 2);
        idx += 2;
        Array.Clear(packetBuf, idx, 4);
        idx += 4;
        Array.Copy(BitConverter.GetBytes(serverId), 0, packetBuf, idx, 4);
        return idx + 4;
    }

    private static void FinishPacket(byte[] packetBuf)
    {
        Array.Clear(packetBuf, 8, 4);
        Array.Copy(BitConverter.GetBytes(Crc32Algorithm.Compute(packetBuf)), 0, packetBuf, 8, 4);
    }

    private void SendPacket(IPEndPoint clientEP, byte[] usefulData, ushort reqProtocolVersion = 1001)
    {
        if (!running || udpSock == null) return;
        byte[] packet = new byte[usefulData.Length + 16];
        int offset = BeginPacket(packet, reqProtocolVersion);
        Array.Copy(usefulData, 0, packet, offset, usefulData.Length);
        FinishPacket(packet);
        try
        {
            udpSock.SendTo(packet, clientEP);
        }
        catch (Exception ex) when (ex is SocketException or ObjectDisposedException)
        {
            // Client went away or the server is stopping; the next request re-registers it.
        }
    }

    private void ProcessIncoming(byte[] localMsg, IPEndPoint clientEP)
    {
        try
        {
            if (localMsg.Length < 20) return;
            if (localMsg[0] != 'D' || localMsg[1] != 'S' || localMsg[2] != 'U' || localMsg[3] != 'C') return;

            int idx = 4;
            ushort version = BitConverter.ToUInt16(localMsg, idx); idx += 2;
            if (version > MaxProtocolVersion) return;

            uint length = BitConverter.ToUInt16(localMsg, idx); idx += 2;
            length += 16;
            if (length > localMsg.Length) return;
            if (length < localMsg.Length)
            {
                byte[] trimmed = new byte[length];
                Array.Copy(localMsg, trimmed, length);
                localMsg = trimmed;
            }

            uint crc = BitConverter.ToUInt32(localMsg, idx);
            localMsg[idx] = 0; localMsg[idx + 1] = 0; localMsg[idx + 2] = 0; localMsg[idx + 3] = 0;
            idx += 4;
            if (crc != Crc32Algorithm.Compute(localMsg)) return;

            idx += 4; // clientId
            uint msgType = BitConverter.ToUInt32(localMsg, idx); idx += 4;

            switch ((MessageType)msgType)
            {
                case MessageType.DSUC_VersionReq:
                {
                    byte[] rsp = new byte[8];
                    Array.Copy(BitConverter.GetBytes((uint)MessageType.DSUS_VersionRsp), 0, rsp, 0, 4);
                    Array.Copy(BitConverter.GetBytes(MaxProtocolVersion), 0, rsp, 4, 2);
                    SendPacket(clientEP, rsp, MaxProtocolVersion);
                    break;
                }
                case MessageType.DSUC_ListPorts:
                {
                    int numPads = BitConverter.ToInt32(localMsg, idx);
                    idx += 4;
                    if (numPads < 0 || numPads > 4 || idx + numPads > localMsg.Length) break;

                    IReadOnlyList<IMotionPad> snapshot = controllers();
                    byte[] rsp = new byte[16];
                    for (int i = 0; i < numPads; i++)
                    {
                        byte slot = localMsg[idx + i];
                        if (slot >= 4) continue;
                        IMotionPad pad = FindBySlot(snapshot, slot);
                        Array.Clear(rsp, 0, rsp.Length);
                        Array.Copy(BitConverter.GetBytes((uint)MessageType.DSUS_PortInfo), 0, rsp, 0, 4);
                        int o = 4;
                        if (pad != null)
                        {
                            rsp[o++] = (byte)pad.PadId;
                            rsp[o++] = (byte)pad.DsuState;
                            rsp[o++] = (byte)pad.DsuModel;
                            rsp[o++] = (byte)pad.DsuConnection;
                            byte[] mac = pad.PadMacAddress?.GetAddressBytes();
                            if (mac != null && mac.Length == 6)
                            {
                                Array.Copy(mac, 0, rsp, o, 6);
                            }
                            o += 6;
                            rsp[o++] = (byte)pad.DsuBattery;
                            rsp[o] = 0;
                        }
                        else
                        {
                            rsp[o] = slot; // disconnected pad slot
                        }
                        SendPacket(clientEP, rsp, MaxProtocolVersion);
                    }
                    break;
                }
                case MessageType.DSUC_PadDataReq:
                {
                    if (idx + 8 > localMsg.Length) break;
                    byte regFlags = localMsg[idx++];
                    byte idToReg = localMsg[idx++];
                    byte[] macBytes = new byte[6];
                    Array.Copy(localMsg, idx, macBytes, 0, 6);
                    var mac = new PhysicalAddress(macBytes);

                    lock (clients)
                    {
                        if (!clients.TryGetValue(clientEP, out var reqTimes))
                        {
                            reqTimes = new ClientRequestTimes();
                            clients[clientEP] = reqTimes;
                        }
                        reqTimes.RequestPadInfo(regFlags, idToReg, mac);
                    }
                    break;
                }
            }
        }
        catch (Exception ex) when (ex is IndexOutOfRangeException or ArgumentException)
        {
            // Malformed packet from the network: drop it.
        }
    }

    private void ReceiveCallback(IAsyncResult iar)
    {
        byte[] packet = null;
        EndPoint endPoint = new IPEndPoint(IPAddress.Any, 0);
        try
        {
            if (iar.AsyncState is Socket sock && running)
            {
                int bytesRead = sock.EndReceiveFrom(iar, ref endPoint);
                if (bytesRead > 0)
                {
                    packet = new byte[bytesRead];
                    Array.Copy(recvBuffer, packet, bytesRead);
                }
            }
        }
        catch (Exception ex) when (ex is SocketException or ObjectDisposedException)
        {
            // Client reset or server stopping; StartReceive below re-arms the socket if still running.
        }

        if (running) StartReceive();
        if (packet != null)
        {
            ProcessIncoming(packet, (IPEndPoint)endPoint);
        }
    }

    private void StartReceive()
    {
        if (!running || udpSock == null) return;
        try
        {
            EndPoint remoteEP = new IPEndPoint(IPAddress.Any, 0);
            udpSock.BeginReceiveFrom(recvBuffer, 0, recvBuffer.Length, SocketFlags.None, ref remoteEP, ReceiveCallback, udpSock);
        }
        catch (SocketException)
        {
            try
            {
                const uint IOC_IN = 0x80000000;
                const uint IOC_VENDOR = 0x18000000;
                uint sioUdpConnReset = IOC_IN | IOC_VENDOR | 12;
                udpSock.IOControl((int)sioUdpConnReset, new byte[] { 0 }, null);
                if (running) StartReceive();
            }
            catch (Exception ex) when (ex is SocketException or ObjectDisposedException)
            {
                AppLog.Warn("UDP", Loc.Pick("Servidor de movimento (DSU) deixou de receber pedidos; reinicie o BetterJoy se o emulador perder o giroscópio", "Motion (DSU) server stopped receiving requests; restart BetterJoy if the emulator loses gyro"), ex);
            }
        }
        catch (ObjectDisposedException)
        {
            // Server stopped while re-arming the receive.
        }
    }

    public void Start(IPAddress ip, int port = 26760)
    {
        if (!AppSettings.GetBool("MotionServer", true))
        {
            form?.AppendTextBox(Loc.Pick("Servidor de movimento desligado.\r\n", "Motion server is OFF.\r\n"));
            return;
        }

        Stop();

        udpSock = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        try
        {
            udpSock.Bind(new IPEndPoint(ip, port));
        }
        catch (SocketException)
        {
            udpSock.Close();
            udpSock = null;
            form?.AppendTextBox(Loc.Pick("Não foi possível iniciar o servidor UDP. Verifique se outra instância ou app CemuHook está a usar a porta.\r\n", "Could not start UDP server. Make sure no other instance or CemuHook app is using the port.\r\n"));
            return;
        }

        byte[] idBytes = new byte[4];
        Random.Shared.NextBytes(idBytes);
        serverId = BitConverter.ToUInt32(idBytes, 0);
        running = true;
        form?.AppendTextBox(Loc.Pick($"Servidor de movimento UDP iniciado em {ip}:{port}\r\n", $"Motion UDP server started on {ip}:{port}\r\n"));
        StartReceive();
    }

    public void Stop()
    {
        running = false;
        if (udpSock != null)
        {
            try { udpSock.Close(); } catch (SocketException) { /* already closed */ }
            udpSock = null;
        }
    }

    private static IMotionPad FindBySlot(IReadOnlyList<IMotionPad> pads, int slot)
    {
        foreach (IMotionPad p in pads)
        {
            if (p.PadId == slot) return p;
        }
        return null;
    }

    private static bool ReportToBuffer(IMotionPad hidReport, byte[] outputData, ref int outIdx)
    {
        OutputControllerDualShock4InputState ds4 = hidReport.GetDs4State();

        outputData[outIdx] = 0;
        if (ds4.dPad is DpadDirection.West or DpadDirection.Northwest or DpadDirection.Southwest) outputData[outIdx] |= 128;
        if (ds4.dPad is DpadDirection.South or DpadDirection.Southwest or DpadDirection.Southeast) outputData[outIdx] |= 64;
        if (ds4.dPad is DpadDirection.East or DpadDirection.Northeast or DpadDirection.Southeast) outputData[outIdx] |= 32;
        if (ds4.dPad is DpadDirection.North or DpadDirection.Northwest or DpadDirection.Northeast) outputData[outIdx] |= 16;
        if (ds4.options) outputData[outIdx] |= 8;
        if (ds4.thumb_right) outputData[outIdx] |= 4;
        if (ds4.thumb_left) outputData[outIdx] |= 2;
        if (ds4.share) outputData[outIdx] |= 1;

        outputData[++outIdx] = 0;
        if (ds4.square) outputData[outIdx] |= 128;
        if (ds4.cross) outputData[outIdx] |= 64;
        if (ds4.circle) outputData[outIdx] |= 32;
        if (ds4.triangle) outputData[outIdx] |= 16;
        if (ds4.shoulder_right) outputData[outIdx] |= 8;
        if (ds4.shoulder_left) outputData[outIdx] |= 4;
        if (ds4.trigger_right_value == byte.MaxValue) outputData[outIdx] |= 2;
        if (ds4.trigger_left_value == byte.MaxValue) outputData[outIdx] |= 1;

        outputData[++outIdx] = (byte)(ds4.ps ? 1 : 0);
        outputData[++outIdx] = (byte)(ds4.touchpad ? 1 : 0);
        outputData[++outIdx] = ds4.thumb_left_x;
        outputData[++outIdx] = ds4.thumb_left_y;
        outputData[++outIdx] = ds4.thumb_right_x;
        outputData[++outIdx] = ds4.thumb_right_y;
        outputData[++outIdx] = (byte)(ds4.dPad is DpadDirection.West or DpadDirection.Northwest or DpadDirection.Southwest ? 255 : 0);
        outputData[++outIdx] = (byte)(ds4.dPad is DpadDirection.South or DpadDirection.Southwest or DpadDirection.Southeast ? 255 : 0);
        outputData[++outIdx] = (byte)(ds4.dPad is DpadDirection.East or DpadDirection.Northeast or DpadDirection.Southeast ? 255 : 0);
        outputData[++outIdx] = (byte)(ds4.dPad is DpadDirection.North or DpadDirection.Northwest or DpadDirection.Northeast ? 255 : 0);
        outputData[++outIdx] = (byte)(ds4.square ? 255 : 0);
        outputData[++outIdx] = (byte)(ds4.cross ? 255 : 0);
        outputData[++outIdx] = (byte)(ds4.circle ? 255 : 0);
        outputData[++outIdx] = (byte)(ds4.triangle ? 255 : 0);
        outputData[++outIdx] = (byte)(ds4.shoulder_right ? 255 : 0);
        outputData[++outIdx] = (byte)(ds4.shoulder_left ? 255 : 0);
        outputData[++outIdx] = ds4.trigger_right_value;
        outputData[++outIdx] = ds4.trigger_left_value;
        outIdx++;
        outIdx += 12; // touch slots

        Array.Copy(BitConverter.GetBytes(hidReport.MotionTimestamp), 0, outputData, outIdx, 8);
        outIdx += 8;

        Vector3 accel = hidReport.GetAccel();
        Array.Copy(BitConverter.GetBytes(accel.Y), 0, outputData, outIdx, 4); outIdx += 4;
        Array.Copy(BitConverter.GetBytes(-accel.Z), 0, outputData, outIdx, 4); outIdx += 4;
        Array.Copy(BitConverter.GetBytes(accel.X), 0, outputData, outIdx, 4); outIdx += 4;

        Vector3 gyro = hidReport.GetGyro();
        Array.Copy(BitConverter.GetBytes(gyro.Y), 0, outputData, outIdx, 4); outIdx += 4;
        Array.Copy(BitConverter.GetBytes(gyro.Z), 0, outputData, outIdx, 4); outIdx += 4;
        Array.Copy(BitConverter.GetBytes(gyro.X), 0, outputData, outIdx, 4); outIdx += 4;

        return true;
    }

    public void NewReportIncoming(IMotionPad hidReport)
    {
        if (!running || udpSock == null) return;

        var targets = new List<IPEndPoint>();
        DateTime utcNow = DateTime.UtcNow;

        lock (clients)
        {
            var expired = new List<IPEndPoint>();
            foreach (var kv in clients)
            {
                ClientRequestTimes req = kv.Value;
                if ((utcNow - req.AllPadsTime).TotalSeconds < 5.0 ||
                    (hidReport.PadId >= 0 && hidReport.PadId <= 3 && (utcNow - req.PadIdsTime[hidReport.PadId]).TotalSeconds < 5.0) ||
                    (hidReport.PadMacAddress != null && req.PadMacsTime.TryGetValue(hidReport.PadMacAddress, out DateTime macTime) && (utcNow - macTime).TotalSeconds < 5.0))
                {
                    targets.Add(kv.Key);
                    continue;
                }

                bool stillActive = false;
                for (int i = 0; i < req.PadIdsTime.Length; i++)
                {
                    if ((utcNow - req.PadIdsTime[i]).TotalSeconds < 5.0)
                    {
                        stillActive = true;
                        break;
                    }
                }
                if (!stillActive)
                {
                    foreach (var m in req.PadMacsTime)
                    {
                        if ((utcNow - m.Value).TotalSeconds < 5.0)
                        {
                            stillActive = true;
                            break;
                        }
                    }
                }
                if (!stillActive) expired.Add(kv.Key);
            }

            foreach (var ep in expired) clients.Remove(ep);
        }

        if (targets.Count == 0) return;

        byte[] packet = new byte[100];
        int num = BeginPacket(packet, MaxProtocolVersion);
        Array.Copy(BitConverter.GetBytes((uint)MessageType.DSUS_PadDataRsp), 0, packet, num, 4);
        num += 4;
        packet[num++] = (byte)hidReport.PadId;
        packet[num++] = (byte)hidReport.DsuState;
        packet[num++] = (byte)hidReport.DsuModel;
        packet[num++] = (byte)hidReport.DsuConnection;

        byte[] mac = hidReport.PadMacAddress?.GetAddressBytes();
        if (mac != null && mac.Length == 6)
        {
            Array.Copy(mac, 0, packet, num, 6);
        }
        num += 6;
        packet[num++] = (byte)hidReport.DsuBattery;
        packet[num++] = 1;
        Array.Copy(BitConverter.GetBytes(hidReport.PacketCount), 0, packet, num, 4);
        num += 4;

        if (!ReportToBuffer(hidReport, packet, ref num)) return;
        FinishPacket(packet);

        foreach (var ep in targets)
        {
            try
            {
                udpSock?.SendTo(packet, ep);
            }
            catch (Exception ex) when (ex is SocketException or ObjectDisposedException)
            {
                // Per-client send failure (client gone): keep serving the others.
            }
        }
    }
}
