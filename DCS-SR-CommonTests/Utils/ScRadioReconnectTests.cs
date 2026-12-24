using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Ciribob.DCS.SimpleRadio.Standalone.Client.Utils;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Ciribob.DCS.SimpleRadio.Standalone.Common.Tests.Utils;

// SC-Radio: reconexion automatica con reloj falso: esperas, un solo intento, cada motivo de parada y GUID nuevo.
[TestClass]
public class ScRadioReconnectTests
{
    // Reloj falso: las esperas no pasan solas; el test las da por cumplidas una a una.
    private sealed class Clock
    {
        public readonly List<double> Waits = new();
        public readonly List<bool> Attempts = new(); // newGuid de cada intento
        public DateTime Now = new(2030, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        public double Random;
        private TaskCompletionSource _wait;
        private TaskCompletionSource<ScRadioReconnectResult> _attempt;

        public ScRadioReconnect Create()
        {
            return new ScRadioReconnect(Attempt, delay: Delay, random: () => Random, now: () => Now);
        }

        public bool Waiting => _wait is { Task.IsCompleted: false };
        public bool Trying => _attempt is { Task.IsCompleted: false };
        public CancellationToken AttemptToken { get; private set; }

        private Task Delay(TimeSpan time, CancellationToken token)
        {
            Waits.Add(Math.Round(time.TotalSeconds, 3));
            var wait = _wait = new TaskCompletionSource();
            token.Register(() => wait.TrySetCanceled(token));
            return wait.Task;
        }

        private Task<ScRadioReconnectResult> Attempt(bool newGuid, CancellationToken token)
        {
            Attempts.Add(newGuid);
            AttemptToken = token;
            _attempt = new TaskCompletionSource<ScRadioReconnectResult>();
            return _attempt.Task;
        }

        public void Elapse()
        {
            Assert.IsTrue(Waiting, "no hay ninguna espera en marcha");
            Now += TimeSpan.FromSeconds(Waits[^1]);
            _wait.SetResult();
        }

        public void Finish(ScRadioReconnectResult result)
        {
            Assert.IsTrue(Trying, "no hay ningun intento en marcha");
            _attempt.SetResult(result);
        }

        public void Cycle(ScRadioReconnectResult result)
        {
            Elapse();
            Finish(result);
        }
    }

    private static ScRadioReconnect Dropped(Clock clock, int sessionSeconds = 600)
    {
        var reconnect = clock.Create();
        reconnect.SessionStarted();
        clock.Now += TimeSpan.FromSeconds(sessionSeconds);
        Assert.IsTrue(reconnect.Lost());
        return reconnect;
    }

    [TestMethod]
    public void Waits_2_5_10_20_and_then_every_30_seconds()
    {
        var clock = new Clock();
        var reconnect = Dropped(clock);

        for (var i = 0; i < 7; i++) clock.Cycle(ScRadioReconnectResult.Unreachable);

        CollectionAssert.AreEqual(new double[] { 2, 5, 10, 20, 30, 30, 30, 30 }, clock.Waits);
        Assert.AreEqual(7, clock.Attempts.Count);
        Assert.IsTrue(reconnect.IsActive, "no se rinde nunca");
    }

    [TestMethod]
    public void The_jitter_only_adds_up_to_a_fifth()
    {
        var clock = new Clock { Random = 0.999999 };
        Dropped(clock);
        for (var i = 0; i < 5; i++) clock.Cycle(ScRadioReconnectResult.Unreachable);

        CollectionAssert.AreEqual(new double[] { 2.4, 6, 12, 24, 36, 36 }, clock.Waits);
    }

    [TestMethod]
    public void Never_reconnects_without_an_accepted_session()
    {
        var clock = new Clock();
        var reconnect = clock.Create();

        Assert.IsFalse(reconnect.Lost());
        Assert.IsFalse(reconnect.IsActive);
        Assert.AreEqual(0, clock.Waits.Count);
    }

    [TestMethod]
    public void Only_one_wait_or_attempt_at_a_time()
    {
        var clock = new Clock();
        var reconnect = Dropped(clock);

        Assert.IsFalse(reconnect.Lost());
        Assert.AreEqual(1, clock.Waits.Count);

        clock.Elapse();
        Assert.IsTrue(clock.Trying);
        Assert.IsFalse(reconnect.Lost());
        Assert.AreEqual(1, clock.Waits.Count, "sin otra espera mientras dura el intento");
        Assert.AreEqual(1, clock.Attempts.Count);
    }

    [TestMethod]
    [DataRow(ScRadioReconnectStop.UserAction)]
    [DataRow(ScRadioReconnectStop.Closing)]
    [DataRow(ScRadioReconnectStop.Kicked)]
    [DataRow(ScRadioReconnectStop.Banned)]
    [DataRow(ScRadioReconnectStop.VersionMismatch)]
    [DataRow(ScRadioReconnectStop.IdleTimeout)]
    [DataRow(ScRadioReconnectStop.PasswordRejected)]
    [DataRow(ScRadioReconnectStop.AudioError)]
    public void Each_reason_stops_it(ScRadioReconnectStop reason)
    {
        // esperando
        var clock = new Clock();
        var reconnect = Dropped(clock);
        Assert.IsTrue(reconnect.Stop(reason));
        Assert.IsFalse(reconnect.IsActive);
        Assert.IsFalse(clock.Waiting, "la espera se cancela");
        Assert.AreEqual(0, clock.Attempts.Count);
        Assert.IsFalse(reconnect.Lost(), "no vuelve a empezar sin otra sesion aceptada");

        // con un intento en curso: su resultado ya no cuenta
        clock = new Clock();
        reconnect = Dropped(clock);
        clock.Elapse();
        reconnect.Stop(reason);
        Assert.IsTrue(clock.AttemptToken.IsCancellationRequested);
        clock.Finish(ScRadioReconnectResult.Unreachable);
        Assert.AreEqual(1, clock.Waits.Count);
        Assert.IsFalse(reconnect.IsActive);

        // antes de que se caiga (el aviso del servidor llega antes que el corte)
        clock = new Clock();
        reconnect = clock.Create();
        reconnect.SessionStarted();
        Assert.IsFalse(reconnect.Stop(reason));
        Assert.IsFalse(reconnect.Lost());
    }

    [TestMethod]
    public void The_list_of_stop_reasons_is_fully_covered()
    {
        var covered = typeof(ScRadioReconnectTests).GetMethod(nameof(Each_reason_stops_it))!
            .GetCustomAttributes(typeof(DataRowAttribute), false)
            .Cast<DataRowAttribute>().Select(row => (ScRadioReconnectStop)row.Data[0]!);

        CollectionAssert.AreEquivalent(Enum.GetValues<ScRadioReconnectStop>(), covered.ToArray());
    }

    [TestMethod]
    public void A_rejected_password_ends_it()
    {
        var clock = new Clock();
        var reconnect = Dropped(clock);

        clock.Cycle(ScRadioReconnectResult.PasswordRejected);

        Assert.IsFalse(reconnect.IsActive);
        Assert.AreEqual(1, clock.Waits.Count);
        Assert.IsFalse(reconnect.Lost());
    }

    [TestMethod]
    public void Once_connected_it_stops_and_a_later_drop_starts_at_2_seconds()
    {
        var clock = new Clock();
        var reconnect = Dropped(clock);
        clock.Cycle(ScRadioReconnectResult.Unreachable);
        clock.Cycle(ScRadioReconnectResult.Connected);

        Assert.IsFalse(reconnect.IsActive);
        Assert.IsFalse(clock.Waiting);

        clock.Now += ScRadioReconnect.StableSession;
        Assert.IsTrue(reconnect.Lost());
        Assert.AreEqual(2, clock.Waits[^1]);
    }

    [TestMethod]
    public void A_server_that_drops_right_after_accepting_does_not_get_a_retry_every_2_seconds()
    {
        var clock = new Clock();
        var reconnect = Dropped(clock);

        for (var i = 0; i < 6; i++)
        {
            clock.Cycle(ScRadioReconnectResult.Connected);
            clock.Now += TimeSpan.FromSeconds(1);
            Assert.IsTrue(reconnect.Lost());
        }

        CollectionAssert.AreEqual(new double[] { 2, 5, 10, 20, 30, 30, 30 }, clock.Waits);
    }

    [TestMethod]
    public void A_drop_during_the_attempt_that_says_connected_keeps_trying()
    {
        var clock = new Clock();
        var reconnect = Dropped(clock);
        clock.Elapse();
        reconnect.Lost();
        clock.Finish(ScRadioReconnectResult.Connected);

        Assert.IsTrue(reconnect.IsActive);
        Assert.IsTrue(clock.Waiting);
    }

    [TestMethod]
    public void Settings_received_during_an_attempt_do_not_change_anything()
    {
        var clock = new Clock();
        var reconnect = Dropped(clock);
        clock.Elapse();
        reconnect.SessionStarted();
        clock.Finish(ScRadioReconnectResult.NotReady);

        Assert.IsTrue(reconnect.IsActive);
        Assert.AreEqual(5, clock.Waits[^1]);
    }

    [TestMethod]
    public void Two_refusals_in_a_row_ask_for_a_new_guid_once()
    {
        var clock = new Clock();
        Dropped(clock);

        for (var i = 0; i < 6; i++) clock.Cycle(ScRadioReconnectResult.Refused);

        CollectionAssert.AreEqual(new[] { false, false, true, false, false, false }, clock.Attempts);
    }

    [TestMethod]
    public void Refusals_that_are_not_in_a_row_keep_the_guid()
    {
        var clock = new Clock();
        Dropped(clock);

        foreach (var result in new[]
                 {
                     ScRadioReconnectResult.Refused, ScRadioReconnectResult.Unreachable, ScRadioReconnectResult.Refused,
                     ScRadioReconnectResult.NotReady, ScRadioReconnectResult.Refused, ScRadioReconnectResult.Unreachable
                 })
            clock.Cycle(result);

        Assert.IsFalse(clock.Attempts.Any(newGuid => newGuid));
    }

    [TestMethod]
    public void The_new_guid_is_asked_again_if_that_attempt_never_reached_the_server()
    {
        var clock = new Clock();
        Dropped(clock);

        clock.Cycle(ScRadioReconnectResult.Refused);
        clock.Cycle(ScRadioReconnectResult.Refused);
        clock.Cycle(ScRadioReconnectResult.Unreachable);
        clock.Cycle(ScRadioReconnectResult.Refused);
        clock.Cycle(ScRadioReconnectResult.Refused);

        CollectionAssert.AreEqual(new[] { false, false, true, true, false }, clock.Attempts);
    }

    [TestMethod]
    public void An_attempt_that_fails_with_an_error_does_not_stop_the_retries()
    {
        var waits = 0;
        var reconnect = new ScRadioReconnect((_, _) => throw new InvalidOperationException("x"),
            delay: (_, token) => ++waits < 3 ? Task.CompletedTask : Task.Delay(Timeout.Infinite, token));
        reconnect.SessionStarted();
        reconnect.Lost();

        Assert.AreEqual(3, waits);
        Assert.IsTrue(reconnect.IsActive);
        reconnect.Stop(ScRadioReconnectStop.Closing);
    }

    [TestMethod]
    public void With_the_real_clock_a_stop_ends_the_wait_at_once()
    {
        var attempts = 0;
        var reconnect = new ScRadioReconnect((_, _) =>
        {
            attempts++;
            return Task.FromResult(ScRadioReconnectResult.Connected);
        });
        reconnect.SessionStarted();
        Assert.IsTrue(reconnect.Lost());
        Assert.IsTrue(reconnect.Stop(ScRadioReconnectStop.UserAction));

        Assert.IsFalse(reconnect.IsActive);
        Assert.AreEqual(0, attempts);
    }
}
