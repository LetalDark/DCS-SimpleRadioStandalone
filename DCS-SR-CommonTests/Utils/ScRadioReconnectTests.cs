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
        public readonly List<double> At = new(); // segundos desde el corte al salir cada intento
        public DateTime LostAt;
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
            At.Add(Math.Round((Now - LostAt).TotalSeconds, 3));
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

        public void Cycle(ScRadioReconnectResult result, double seconds = 0)
        {
            Elapse();
            Now += TimeSpan.FromSeconds(seconds); // lo que dura el intento
            Finish(result);
        }
    }

    private static ScRadioReconnect Dropped(Clock clock, int sessionSeconds = 600)
    {
        var reconnect = clock.Create();
        reconnect.SessionStarted();
        clock.Now += TimeSpan.FromSeconds(sessionSeconds);
        clock.LostAt = clock.Now;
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
    public void Continued_refusals_retry_at_47_and_renew_the_guid_once_after_a_minute()
    {
        var clock = new Clock();
        Dropped(clock);

        for (var i = 0; i < 8; i++) clock.Cycle(ScRadioReconnectResult.Refused);

        CollectionAssert.AreEqual(new double[] { 2, 7, 17, 37, 47, 77, 107, 137 }, clock.At);
        CollectionAssert.AreEqual(new[] { false, false, false, false, false, true, false, false }, clock.Attempts);
    }

    [TestMethod]
    public void With_the_most_jitter_the_early_retry_is_at_50()
    {
        var clock = new Clock { Random = 0.999999 };
        Dropped(clock);

        for (var i = 0; i < 7; i++) clock.Cycle(ScRadioReconnectResult.Refused);

        CollectionAssert.AreEqual(new double[] { 2.4, 8.4, 20.4, 44.4, 50, 86, 122 }, clock.At);
        CollectionAssert.AreEqual(new[] { false, false, false, false, false, true, false }, clock.Attempts);
    }

    // El servidor cambia la conexion vieja por la que llega de otra IP cuando la vieja lleva 45 s callada.
    [TestMethod]
    [DataRow(0.0)]
    [DataRow(0.5)]
    [DataRow(0.999999)]
    public void A_network_that_comes_back_at_once_from_another_address_gets_in_at_47_to_50(double random)
    {
        var clock = new Clock { Random = random };
        var reconnect = Dropped(clock);

        while (reconnect.IsActive && clock.At.Count < 10)
        {
            clock.Elapse();
            clock.Finish(clock.At[^1] >= 45 ? ScRadioReconnectResult.Connected : ScRadioReconnectResult.Refused);
        }

        Assert.IsFalse(reconnect.IsActive);
        Assert.AreEqual(5, clock.At.Count);
        Assert.IsTrue(clock.At[^1] is >= 47 and <= 50, $"entro a los {clock.At[^1]} s");
        Assert.IsFalse(clock.Attempts.Any(newGuid => newGuid));
    }

    [TestMethod]
    public void Any_jitter_keeps_the_early_retry_without_fast_loops_or_an_early_new_guid()
    {
        var random = new Random(1);
        for (var run = 0; run < 500; run++)
        {
            var clock = new Clock();
            Dropped(clock);

            for (var i = 0; i < 8; i++)
            {
                clock.Random = random.NextDouble();
                clock.Cycle(ScRadioReconnectResult.Refused, random.NextDouble() / 2);
            }

            Assert.IsTrue(clock.At.Any(at => at is >= 45 and <= 50.001), $"vuelta {run}: {string.Join(' ', clock.At)}");
            Assert.IsTrue(clock.Waits.All(wait => wait >= 2), $"vuelta {run}: {string.Join(' ', clock.Waits)}");
            Assert.AreEqual(1, clock.Attempts.Count(newGuid => newGuid), $"vuelta {run}");
            Assert.IsTrue(clock.At[clock.Attempts.IndexOf(true)] >= 60, $"vuelta {run}");
        }
    }

    [TestMethod]
    public void A_server_that_never_answers_still_gets_the_early_retry_2_seconds_later()
    {
        var clock = new Clock();
        Dropped(clock);

        for (var i = 0; i < 5; i++) clock.Cycle(ScRadioReconnectResult.Refused, 10);

        // el cuarto salio a los 37 y acabo a los 47: el siguiente no sale pegado, sino 2 s despues
        CollectionAssert.AreEqual(new double[] { 2, 17, 37, 49, 89 }, clock.At);
        CollectionAssert.AreEqual(new[] { false, false, false, false, true }, clock.Attempts);
    }

    [TestMethod]
    public void A_single_refusal_at_37_is_enough_for_the_early_retry()
    {
        var clock = new Clock();
        Dropped(clock);

        for (var i = 0; i < 3; i++) clock.Cycle(ScRadioReconnectResult.Unreachable);
        clock.Cycle(ScRadioReconnectResult.Refused);
        clock.Cycle(ScRadioReconnectResult.Unreachable);
        clock.Cycle(ScRadioReconnectResult.Unreachable);

        CollectionAssert.AreEqual(new double[] { 2, 7, 17, 37, 47, 77 }, clock.At);
    }

    [TestMethod]
    public void Without_refusals_or_with_late_ones_the_steps_do_not_change()
    {
        var clock = new Clock();
        Dropped(clock);

        for (var i = 0; i < 4; i++) clock.Cycle(ScRadioReconnectResult.Unreachable);
        for (var i = 0; i < 3; i++) clock.Cycle(ScRadioReconnectResult.Refused);

        CollectionAssert.AreEqual(new double[] { 2, 7, 17, 37, 67, 97, 127 }, clock.At);
        CollectionAssert.AreEqual(new[] { false, false, false, false, false, false, true }, clock.Attempts);
    }

    [TestMethod]
    public void A_drop_right_after_getting_back_in_counts_from_that_drop()
    {
        var clock = new Clock();
        var reconnect = Dropped(clock);
        for (var i = 0; i < 5; i++) clock.Cycle(ScRadioReconnectResult.Refused);

        // entra a los 77 s y se cae antes de que el intento acabe
        clock.Elapse();
        clock.LostAt = clock.Now;
        reconnect.Lost();
        clock.Finish(ScRadioReconnectResult.Connected);
        clock.At.Clear();
        clock.Attempts.Clear();

        for (var i = 0; i < 3; i++) clock.Cycle(ScRadioReconnectResult.Refused);

        CollectionAssert.AreEqual(new double[] { 30, 47, 77 }, clock.At);
        Assert.IsFalse(clock.Attempts.Any(newGuid => newGuid), "ya se renovo una vez en esta reconexion");
    }

    [TestMethod]
    public void Setting_the_clock_back_does_not_stretch_a_wait()
    {
        var clock = new Clock();
        Dropped(clock);
        clock.Cycle(ScRadioReconnectResult.Refused);

        clock.Now -= TimeSpan.FromHours(1);
        for (var i = 0; i < 4; i++) clock.Cycle(ScRadioReconnectResult.Refused);

        CollectionAssert.AreEqual(new double[] { 2, 5, 10, 20, 30, 30 }, clock.Waits);
    }

    [TestMethod]
    public void Refusals_that_are_not_in_a_row_keep_the_guid()
    {
        var clock = new Clock();
        Dropped(clock);

        for (var i = 0; i < 3; i++)
        {
            clock.Cycle(ScRadioReconnectResult.Refused);
            clock.Cycle(ScRadioReconnectResult.Unreachable);
            clock.Cycle(ScRadioReconnectResult.Refused);
            clock.Cycle(ScRadioReconnectResult.NotReady);
        }

        Assert.IsTrue(clock.At[^1] > 120);
        Assert.IsFalse(clock.Attempts.Any(newGuid => newGuid));
    }

    [TestMethod]
    public void The_new_guid_is_asked_again_if_that_attempt_never_reached_the_server()
    {
        var clock = new Clock();
        Dropped(clock);

        for (var i = 0; i < 4; i++) clock.Cycle(ScRadioReconnectResult.Unreachable);
        clock.Cycle(ScRadioReconnectResult.Refused);
        clock.Cycle(ScRadioReconnectResult.Refused);
        clock.Cycle(ScRadioReconnectResult.Unreachable);
        clock.Cycle(ScRadioReconnectResult.Refused);
        clock.Cycle(ScRadioReconnectResult.Refused);

        CollectionAssert.AreEqual(new[] { false, false, false, false, false, false, true, true, false },
            clock.Attempts);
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
