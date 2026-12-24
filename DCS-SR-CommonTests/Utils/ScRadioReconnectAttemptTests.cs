using System;
using System.Threading;
using System.Threading.Tasks;
using Ciribob.DCS.SimpleRadio.Standalone.Client.Utils;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Ciribob.DCS.SimpleRadio.Standalone.Common.Tests.Utils;

// SC-Radio: un intento de reconexion contra un cliente falso: como acaba segun lo que haga el servidor.
[TestClass]
public class ScRadioReconnectAttemptTests
{
    private sealed class Link : IScRadioReconnectLink
    {
        public bool Resolves = true;
        public double? TcpAfter = 0; // segundos; null: no se llega
        public double? ReadyAfter = 0; // segundos desde que se llega; null: no contesta
        public double? CloseAfter; // segundos desde el principio; null: no se cierra
        public double? ReplyAfter = 0; // respuesta a la contrasena; null: no contesta
        public bool Rejects;

        public double Elapsed;
        public bool Connecting;
        public int Connects, Passwords, Disconnects;
        public bool? NewGuid;
        private double _passwordAt = double.MaxValue;
        private bool _disconnected;

        private bool Closed => _disconnected || Elapsed >= CloseAfter;
        public bool IsConnected => Connecting && !Closed;
        public bool TcpReached => Connecting && Elapsed >= TcpAfter;
        public bool Ready => TcpReached && !Closed && Elapsed >= TcpAfter + ReadyAfter;
        public bool EamAvailable { get; set; } = true;
        private bool Replied => Elapsed >= _passwordAt + ReplyAfter;
        public bool InEam => Replied && !Rejects;
        public bool PasswordRejected => Replied && Rejects;

        public Task<bool> CanResolveAsync(CancellationToken token)
        {
            return Task.FromResult(Resolves);
        }

        public Task ConnectAsync(bool newGuid)
        {
            Connects++;
            NewGuid = newGuid;
            Connecting = true;
            return Task.CompletedTask;
        }

        public Task SendPasswordAsync()
        {
            Passwords++;
            _passwordAt = Elapsed;
            return Task.CompletedTask;
        }

        public void Disconnect()
        {
            Disconnects++;
            _disconnected = true;
        }

        public Task Delay(TimeSpan time, CancellationToken token)
        {
            Elapsed += time.TotalSeconds;
            return Task.CompletedTask;
        }
    }

    private static ScRadioReconnectResult Run(Link link, bool eam = true, bool newGuid = false)
    {
        var task = ScRadioReconnectAttempt.RunAsync(link, newGuid, eam, CancellationToken.None, link.Delay);
        Assert.IsTrue(task.IsCompleted);
        return task.Result;
    }

    [TestMethod]
    public void Connects_and_goes_back_into_eam()
    {
        var link = new Link { TcpAfter = 1, ReadyAfter = 1, ReplyAfter = 1 };

        Assert.AreEqual(ScRadioReconnectResult.Connected, Run(link, newGuid: true));
        Assert.AreEqual(1, link.Passwords);
        Assert.AreEqual(0, link.Disconnects);
        Assert.AreEqual(true, link.NewGuid);
    }

    [TestMethod]
    public void Without_eam_before_no_password_is_sent()
    {
        var link = new Link();

        Assert.AreEqual(ScRadioReconnectResult.Connected, Run(link, false));
        Assert.AreEqual(0, link.Passwords);
    }

    [TestMethod]
    public void An_address_that_does_not_resolve_is_not_even_tried()
    {
        var link = new Link { Resolves = false };

        Assert.AreEqual(ScRadioReconnectResult.Unreachable, Run(link));
        Assert.AreEqual(0, link.Connects);
    }

    [TestMethod]
    public void A_server_that_is_not_there_is_unreachable()
    {
        var refused = new Link { TcpAfter = null, CloseAfter = 1 };
        var silent = new Link { TcpAfter = null };

        Assert.AreEqual(ScRadioReconnectResult.Unreachable, Run(refused));
        Assert.AreEqual(ScRadioReconnectResult.Unreachable, Run(silent));
        Assert.AreEqual(1, silent.Disconnects, "no se deja un intento abierto");
        Assert.IsTrue(silent.Elapsed <= ScRadioReconnectAttempt.ConnectSeconds + ScRadioReconnectAttempt.ReplySeconds + 1);
    }

    [TestMethod]
    public void A_server_that_closes_or_never_answers_has_refused()
    {
        var closes = new Link { ReadyAfter = null, CloseAfter = 1 };
        var silent = new Link { ReadyAfter = null };

        Assert.AreEqual(ScRadioReconnectResult.Refused, Run(closes));
        Assert.AreEqual(ScRadioReconnectResult.Refused, Run(silent));
        Assert.AreEqual(1, silent.Disconnects);
        Assert.AreEqual(0, silent.Passwords);
    }

    [TestMethod]
    public void A_rejected_password_disconnects_and_says_so()
    {
        var link = new Link { Rejects = true };

        Assert.AreEqual(ScRadioReconnectResult.PasswordRejected, Run(link));
        Assert.AreEqual(1, link.Disconnects);
    }

    [TestMethod]
    public void No_eam_or_no_reply_to_the_password_is_tried_again_later()
    {
        var disabled = new Link { EamAvailable = false };
        var silent = new Link { ReplyAfter = null };

        Assert.AreEqual(ScRadioReconnectResult.NotReady, Run(disabled));
        Assert.AreEqual(ScRadioReconnectResult.NotReady, Run(silent));
        Assert.AreEqual(1, disabled.Disconnects);
        Assert.AreEqual(1, silent.Disconnects);
    }

    [TestMethod]
    public void Cancelled_midway_it_leaves_the_connection_to_whoever_cancelled()
    {
        using var cts = new CancellationTokenSource();
        var link = new Link { ReadyAfter = null };
        var task = ScRadioReconnectAttempt.RunAsync(link, false, true, cts.Token, (time, token) =>
        {
            cts.Cancel();
            return Task.FromCanceled(token);
        });

        Assert.IsTrue(task.IsCompleted);
        Assert.AreEqual(ScRadioReconnectResult.Unreachable, task.Result);
        Assert.AreEqual(0, link.Disconnects);
        Assert.AreEqual(0, link.Passwords);
    }
}
