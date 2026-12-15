using System.Reflection;
using System.Runtime.CompilerServices;
using Ecopath.EwE;
using Ecopath.EwE.Wrapper;
using Ecopath.Services;
using Eii.BlobStore;
using Eii.ControlledVocabularies.Core;
using Eii.ControlledVocabularies.Descriptors;
using EwEBridge.Ecospace;
using EwECore;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace Ecopath.Tests.EwE;

public class EwEControllerShutdownTests
{
    private readonly Mock<IEwECore> m_core = new();

    public EwEControllerShutdownTests()
    {
        RuntimeHelpers.RunClassConstructor(typeof(Ecopath.EwE.Wrapper.EwECore).TypeHandle);
    }

    [Theory]
    [InlineData(EwEController.RunStates.running)]
    [InlineData(EwEController.RunStates.waiting)]
    public async Task StopAsync_WaitsForWorkerAndCallbacksBeforeTeardown(EwEController.RunStates state)
    {
        // Arrange
        var controller = CreateController();
        using var releaseWorker = new ManualResetEventSlim();
        using var stopRequested = new ManualResetEventSlim();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var callbackFinished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        m_core.Setup(core => core.StopEcospace()).Callback(() => stopRequested.Set());
        var worker = StartWorker(controller, () =>
        {
            started.SetResult();
            if (!stopRequested.Wait(TimeSpan.FromSeconds(10)))
                throw new TimeoutException("Stop was not requested.");
            InvokeBridge(controller, cEcospaceBridgePlugin.EventType.EndRun);
            callbackFinished.SetResult();
            if (!releaseWorker.Wait(TimeSpan.FromSeconds(10)))
                throw new TimeoutException("Worker was not released.");
        }, state);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        m_core.Setup(core => core.Teardown()).Callback(() => worker.IsAlive.Should().BeFalse());

        try
        {
            // Act
            var stop = controller.StopAsync();
            await callbackFinished.Task.WaitAsync(TimeSpan.FromSeconds(5));

            // Assert
            stop.IsCompleted.Should().BeFalse();
            controller.RunState.Should().Be(EwEController.RunStates.stopping);
            m_core.Verify(core => core.Teardown(), Times.Never());
            m_core.Verify(core => core.DiscardChanges(), Times.Never());
            releaseWorker.Set();
            (await stop).Should().BeTrue();
            worker.IsAlive.Should().BeFalse();
            controller.RunState.Should().Be(EwEController.RunStates.idle);
            m_core.Verify(core => core.Teardown(), Times.Once());
        }
        finally
        {
            stopRequested.Set();
            releaseWorker.Set();
            worker.Join(5000);
        }
    }

    [Fact]
    public async Task StopAsync_OnTimeoutRetainsWorkerAndCore_AndAllowsRetry()
    {
        // Arrange
        var controller = CreateController();
        var configuration = new EwEConfiguration();
        SetField(controller, "_configuration", configuration);
        using var releaseWorker = new ManualResetEventSlim();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var worker = StartWorker(controller, () =>
        {
            started.SetResult();
            if (!releaseWorker.Wait(TimeSpan.FromSeconds(10)))
                throw new TimeoutException("Worker was not released.");
        });
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));

        try
        {
            // Act
            var stopped = await controller.StopAsync(0);
            InvokeBridge(controller, cEcospaceBridgePlugin.EventType.EndTimeStep);
            InvokeBridge(controller, cEcospaceBridgePlugin.EventType.EndRun);

            // Assert
            stopped.Should().BeFalse();
            worker.IsAlive.Should().BeTrue();
            GetField(controller, "_thread").Should().BeSameAs(worker);
            GetField(controller, "_configuration").Should().BeSameAs(configuration);
            controller.RunState.Should().Be(EwEController.RunStates.stopping);
            m_core.Verify(core => core.Teardown(), Times.Never());
            m_core.Verify(core => core.DiscardChanges(), Times.Never());
            m_core.VerifySet(core => core.EcospacePaused = true, Times.Never());
            releaseWorker.Set();
            worker.Join(5000).Should().BeTrue();
            (await controller.StopAsync()).Should().BeTrue();
            controller.Dispose();
            m_core.Verify(core => core.Teardown(), Times.Once());
        }
        finally
        {
            releaseWorker.Set();
            worker.Join(5000);
        }
    }

    [Fact]
    public async Task StopAsync_ConcurrentRequestsAndDisposal_TeardownOnlyOnce()
    {
        // Arrange
        var controller = CreateController();
        using var releaseWorker = new ManualResetEventSlim();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var worker = StartWorker(controller, () =>
        {
            started.SetResult();
            if (!releaseWorker.Wait(TimeSpan.FromSeconds(10)))
                throw new TimeoutException("Worker was not released.");
        });
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));

        try
        {
            // Act
            var stops = Enumerable.Range(0, 4).Select(_ => controller.StopAsync()).ToArray();
            releaseWorker.Set();
            var results = await Task.WhenAll(stops);
            controller.Dispose();
            InvokeBridge(controller, cEcospaceBridgePlugin.EventType.EndRun);

            // Assert
            results.Should().Equal(true, true, true, true);
            worker.IsAlive.Should().BeFalse();
            m_core.Verify(core => core.Teardown(), Times.Once());
            m_core.Verify(core => core.DiscardChanges(), Times.Never());
            m_core.Verify(core => core.StopEcospace(), Times.Once());
        }
        finally
        {
            releaseWorker.Set();
            worker.Join(5000);
        }
    }

    [Fact]
    public async Task EndRun_DoesNotLoseWorkerBeforeItExits()
    {
        // Arrange
        var controller = CreateController();
        using var releaseWorker = new ManualResetEventSlim();
        var callbackFinished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var worker = StartWorker(controller, () =>
        {
            InvokeBridge(controller, cEcospaceBridgePlugin.EventType.EndRun);
            callbackFinished.SetResult();
            if (!releaseWorker.Wait(TimeSpan.FromSeconds(10)))
                throw new TimeoutException("Worker was not released.");
        });

        try
        {
            // Act
            await callbackFinished.Task.WaitAsync(TimeSpan.FromSeconds(5));

            // Assert
            m_core.Verify(core => core.DiscardChanges(), Times.Never());
            GetField(controller, "_thread").Should().BeSameAs(worker);
            worker.IsAlive.Should().BeTrue();
            controller.RunState.Should().Be(EwEController.RunStates.running);
            releaseWorker.Set();
            worker.Join(5000).Should().BeTrue();
            controller.RunState.Should().Be(EwEController.RunStates.idle);
            (await controller.StopAsync()).Should().BeTrue();
            m_core.Verify(core => core.Teardown(), Times.Once());
        }
        finally
        {
            releaseWorker.Set();
            worker.Join(5000);
        }
    }

    [Fact]
    public async Task StopAsync_WakesPendingStep_AndPreventsResumeAfterStop()
    {
        // Arrange
        var controller = CreateController();
        typeof(EwEController).GetProperty(nameof(EwEController.RunState))!
            .SetValue(controller, EwEController.RunStates.waiting);
        var step = controller.ContinueAsync();

        // Act
        var stopped = await controller.StopAsync();
        var stepCompleted = await step.WaitAsync(TimeSpan.FromSeconds(5));
        var resumed = await controller.ContinueAsync();

        // Assert
        stopped.Should().BeTrue();
        stepCompleted.Should().BeFalse();
        resumed.Should().BeFalse();
        m_core.VerifySet(core => core.EcospacePaused = false, Times.Once());
        m_core.Verify(core => core.Teardown(), Times.Once());
    }

    [Fact]
    public async Task ContinueAsync_WhenWorkerPauses_CompletesSuccessfully()
    {
        // Arrange
        var controller = CreateController();
        typeof(EwEController).GetProperty(nameof(EwEController.RunState))!
            .SetValue(controller, EwEController.RunStates.waiting);

        // Act
        var step = controller.ContinueAsync();
        typeof(EwEController).GetProperty(nameof(EwEController.RunState))!
            .SetValue(controller, EwEController.RunStates.waiting);
        var completed = await step.WaitAsync(TimeSpan.FromSeconds(5));

        // Assert
        completed.Should().BeTrue();
        controller.IsWaiting.Should().BeTrue();
        m_core.VerifySet(core => core.EcospacePaused = false, Times.Once());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ContinueAsync_WhenWorkerExits_DistinguishesCompletionFromFailure(bool fails)
    {
        // Arrange
        var controller = CreateController();
        using var releaseWorker = new ManualResetEventSlim();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var worker = StartWorker(controller, () =>
        {
            started.SetResult();
            if (!releaseWorker.Wait(TimeSpan.FromSeconds(10)))
                throw new TimeoutException("Worker was not released.");
            if (fails)
                throw new InvalidOperationException("Engine failed");
        }, EwEController.RunStates.waiting);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));

        try
        {
            // Act
            var step = controller.ContinueAsync();
            releaseWorker.Set();
            var completed = await step.WaitAsync(TimeSpan.FromSeconds(5));

            // Assert
            completed.Should().Be(!fails);
            worker.Join(5000).Should().BeTrue();
            controller.RunState.Should().Be(EwEController.RunStates.idle);
            (await controller.StopAsync()).Should().BeTrue();
        }
        finally
        {
            releaseWorker.Set();
            worker.Join(5000);
        }
    }

    [Fact]
    public async Task StopAsync_DuringEngineStartup_ReassertsStopAtFirstCallback()
    {
        // Arrange
        var controller = CreateController();
        using var releaseWorker = new ManualResetEventSlim();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var stops = 0;
        m_core.Setup(core => core.StopEcospace()).Callback(() =>
        {
            if (Interlocked.Increment(ref stops) == 1)
                releaseWorker.Set();
        });
        var worker = StartWorker(controller, () =>
        {
            started.SetResult();
            if (!releaseWorker.Wait(TimeSpan.FromSeconds(10)))
                throw new TimeoutException("Stop was not requested.");
            InvokeBridge(controller, cEcospaceBridgePlugin.EventType.BeginRun);
        }, EwEController.RunStates.starting);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));

        try
        {
            // Act
            var stopped = await controller.StopAsync();

            // Assert
            stopped.Should().BeTrue();
            worker.IsAlive.Should().BeFalse();
            m_core.Verify(core => core.StopEcospace(), Times.Exactly(2));
            m_core.Verify(core => core.Teardown(), Times.Once());
        }
        finally
        {
            releaseWorker.Set();
            worker.Join(5000);
        }
    }

    [Fact]
    public async Task StopAsync_DuringConfiguration_DoesNotTeardownUntilInitializationReleasesCore()
    {
        // Arrange
        var configurationService = new Mock<IEwEConfigurationService>();
        var configuration = new TaskCompletionSource<IEwEConfiguration>(TaskCreationOptions.RunContinuationsAsynchronously);
        configurationService.Setup(service => service.CreateConfigurationAsync("scenario", It.IsAny<DateTime>(), It.IsAny<DateTime>(), It.IsAny<CancellationToken>()))
            .Returns(configuration.Task);
        m_core.SetupGet(core => core.PluginManager).Returns(Mock.Of<IPluginManager>());
        Mock.Get(m_core.Object.PluginManager).Setup(manager => manager.GetPlugins(It.IsAny<Type>()))
            .Returns(new List<EwECore.Plugins.IPlugin>());
        var controller = CreateController(configurationService.Object);
        var contract = new SURIMI.Datamodel.SurimiContract
        {
            Simulation = new SURIMI.Datamodel.Simulation(),
            Standards = new SURIMI.Datamodel.Standards(),
            Items = new SURIMI.Datamodel.Items()
        };
        var start = controller.StartAsync(contract, "scenario", "", CancellationToken.None);

        try
        {
            // Act
            var stopped = await controller.StopAsync(0);

            // Assert
            stopped.Should().BeFalse();
            start.IsCompleted.Should().BeFalse();
            m_core.Verify(core => core.Teardown(), Times.Never());
            configuration.SetException(new InvalidOperationException("Configuration interrupted"));
            Func<Task> awaitStart = async () => await start;
            await awaitStart.Should().ThrowAsync<InvalidOperationException>().WithMessage("Configuration interrupted");
            (await controller.StopAsync()).Should().BeTrue();
            m_core.Verify(core => core.Teardown(), Times.Once());
        }
        finally
        {
            configuration.TrySetCanceled();
        }
    }

    private EwEController CreateController(IEwEConfigurationService? configurationService = null) => new(NullLogger<EwEController>.Instance,
        configurationService ?? Mock.Of<IEwEConfigurationService>(), m_core.Object,
        Mock.Of<IKeyFieldDescriptorRegistry>(), Mock.Of<IMultiLevelKeyFactory>(),
        Mock.Of<IBlobStore>(), Mock.Of<IHcrInitialisationFileService>());

    private Thread StartWorker(EwEController controller, Action run, EwEController.RunStates state = EwEController.RunStates.running)
    {
        m_core.Setup(core => core.RunEcospace(ref It.Ref<cCore.EcoSpaceInterfaceDelegate?>.IsAny)).Callback(run);
        var worker = new Thread(() => typeof(EwEController)
            .GetMethod("RunEcospace", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(controller, null));
        SetField(controller, "_thread", worker);
        typeof(EwEController).GetProperty(nameof(EwEController.RunState))!.SetValue(controller, state);
        worker.Start();
        return worker;
    }

    private static void InvokeBridge(EwEController controller, cEcospaceBridgePlugin.EventType eventType) =>
        typeof(EwEController).GetMethod("BridgeCallback", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(controller, [eventType, 1]);

    private static void SetField(EwEController controller, string name, object value) =>
        typeof(EwEController).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(controller, value);

    private static object? GetField(EwEController controller, string name) =>
        typeof(EwEController).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(controller);
}
