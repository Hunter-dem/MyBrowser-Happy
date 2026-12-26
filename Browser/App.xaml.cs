using System;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Diagnostics;
using System.Security.Principal;
using System.Runtime.InteropServices;
using System.Windows;
namespace Zatmenie;
public partial class App : Application {
    readonly CancellationTokenSource ending=new();
    NamedPipeServerStream? receiver;
    [DllImport("kernel32.dll")] static extern bool GetNamedPipeServerProcessId(Microsoft.Win32.SafeHandles.SafePipeHandle pipe,out uint processId);
    [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(uint processId);
    protected override void OnStartup(StartupEventArgs e){
        base.OnStartup(e);
        using var identity=WindowsIdentity.GetCurrent();
        using var current=Process.GetCurrentProcess();
        string channel=$"Zatmenie.Links.{identity.User!.Value}.{current.SessionId}";
        string link=LinkTarget.Parse(e.Args);
        try{
            receiver=new NamedPipeServerStream(channel,PipeDirection.InOut,1,PipeTransmissionMode.Byte,
                PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly);
        }catch(Exception error) when(error is IOException or UnauthorizedAccessException){
            try{
                using var client=new NamedPipeClientStream(".",channel,PipeDirection.InOut,PipeOptions.CurrentUserOnly|PipeOptions.Asynchronous);
                client.Connect(3500);
                if(GetNamedPipeServerProcessId(client.SafePipeHandle,out var pid))AllowSetForegroundWindow(pid);
                using var writer=new BinaryWriter(client,Encoding.UTF8,true);
                byte[] bytes=Encoding.UTF8.GetBytes(link);
                writer.Write(bytes.Length);writer.Write(bytes);writer.Flush();
                var ack=new byte[1];
                using var timeout=new CancellationTokenSource(5000);
                if(client.ReadAsync(ack.AsMemory(),timeout.Token).AsTask().ConfigureAwait(false).GetAwaiter().GetResult()!=1||ack[0]!=1)
                    throw new IOException("Окно не приняло ссылку");
            }catch(Exception ex){
                MessageBox.Show("Не удалось передать ссылку в открытое окно\n"+ex.Message,"Затмение");
            }
            Shutdown();return;
        }
        var main=new MainWindow();
        MainWindow=main;
        if(link.Length!=0)main.ReceiveLink(link);
        main.Show();
        _=Serve(receiver,Dispatcher,ending.Token);
    }

    static async Task Serve(NamedPipeServerStream pipe,System.Windows.Threading.Dispatcher dispatcher,CancellationToken stop){
        while(!stop.IsCancellationRequested){
            try{
                await pipe.WaitForConnectionAsync(stop).ConfigureAwait(false);
                using var limit=CancellationTokenSource.CreateLinkedTokenSource(stop);
                limit.CancelAfter(5000);
                var header=new byte[4];
                await pipe.ReadExactlyAsync(header,limit.Token).ConfigureAwait(false);
                int length=BitConverter.ToInt32(header);
                if(length<0||length>131072)continue;
                var data=new byte[length];
                await pipe.ReadExactlyAsync(data,limit.Token).ConfigureAwait(false);
                var target=Encoding.UTF8.GetString(data);
                if(length!=0&&!LinkTarget.Valid(target))continue;
                await dispatcher.InvokeAsync(()=>Zatmenie.MainWindow.MostRecent?.ReceiveLink(target));
                await pipe.WriteAsync(new byte[]{1},limit.Token).ConfigureAwait(false);
                // Wait for the sender to consume the acknowledgement and close its handle.
                await pipe.ReadAsync(header.AsMemory(0,1),limit.Token).ConfigureAwait(false);
            }catch(OperationCanceledException){}catch(IOException){}
            catch(ObjectDisposedException){return;}
            finally{
                try{if(pipe.IsConnected)pipe.Disconnect();}catch(IOException){}catch(ObjectDisposedException){}
            }
        }
    }
    protected override void OnExit(ExitEventArgs e){
        ending.Cancel();receiver?.Dispose();
        base.OnExit(e);
    }
}
