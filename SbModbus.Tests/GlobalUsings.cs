global using System.Net;
global using System.Threading.Tasks;
global using Xunit;
// 协议层命名空间随 P2+ 移植逐步补回：
// global using SbModbus.Protocol.Modbus;
// global using SbModbus.Protocol.Modbus.ModbusClient;
// global using SbModbus.Protocol.Modbus.ModbusServer;
global using SbModbus.Transports;
global using SbModbus.Transports.NetTransports;
global using SbModbus.Transports.NetCore;
global using SbModbus.Transports.SerialPortTransports;
global using SbModbus.Transports.PipeTransports;
global using SbModbus.Transports.Utils;
global using SbModbus.Transports.Utils.Checks;
