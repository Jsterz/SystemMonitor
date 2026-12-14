using SystemMonitor.Models;
using SystemMonitor.ViewModels;
using Xunit;

namespace SystemMonitor.Tests;

public sealed class OverlayViewModelTests
{
  private static SystemSnapshot Snapshot(double? fps) => new()
  {
    FpsCurrent = fps,
    FpsAverage = fps,
    FpsOnePercentLow = fps
  };

  [Fact]
  public void Update_WithFpsAppendsHistoryPoints()
  {
    var viewModel = new OverlayViewModel();

    for (var i = 1; i <= 10; i++)
    {
      viewModel.Update(Snapshot(60 + i));
    }

    Assert.Equal(10, viewModel.FpsHistoryPoints.Count);
  }

  [Fact]
  public void Update_WithoutFpsKeepsExistingHistoryCollectionInstance()
  {
    var viewModel = new OverlayViewModel();
    viewModel.Update(Snapshot(60));
    viewModel.Update(Snapshot(120));

    var points = viewModel.FpsHistoryPoints;
    Assert.Equal(2, points.Count);

    // Nothing was appended: the early-out must not even raise a new
    // collection, so the polyline is not re-rendered.
    for (var i = 0; i < 4; i++)
    {
      viewModel.Update(Snapshot(null));
    }

    Assert.Same(points, viewModel.FpsHistoryPoints);
    Assert.Equal(2, viewModel.FpsHistoryPoints.Count);
  }

  [Fact]
  public void Update_WithoutFpsClearsHistoryAfterFiveConsecutiveUpdates()
  {
    var viewModel = new OverlayViewModel();
    viewModel.Update(Snapshot(60));

    for (var i = 0; i < 4; i++)
    {
      viewModel.Update(Snapshot(null));
    }

    // Four stale updates alone keep the graph...
    Assert.Single(viewModel.FpsHistoryPoints);

    // ...the fifth clears it.
    viewModel.Update(Snapshot(null));

    var cleared = viewModel.FpsHistoryPoints;
    Assert.Empty(cleared);

    // Further no-FPS updates must not re-clear (no new collection churn).
    viewModel.Update(Snapshot(null));
    viewModel.Update(Snapshot(null));
    Assert.Same(cleared, viewModel.FpsHistoryPoints);
  }

  [Fact]
  public void Update_WithFpsAfterStaleClearRebuildsHistory()
  {
    var viewModel = new OverlayViewModel();
    viewModel.Update(Snapshot(60));
    Assert.NotEmpty(viewModel.FpsHistoryPoints);

    // Drive the stale clear through the update path itself: five
    // consecutive no-FPS updates drop the graph.
    for (var i = 0; i < 5; i++)
    {
      viewModel.Update(Snapshot(null));
    }

    Assert.Empty(viewModel.FpsHistoryPoints);

    // A returning game rebuilds it.
    viewModel.Update(Snapshot(90));

    Assert.Single(viewModel.FpsHistoryPoints);
  }

  [Fact]
  public void ClearFpsHistory_EmptiesPointsWithoutNewInstanceWhenAlreadyEmpty()
  {
    var viewModel = new OverlayViewModel();
    var initial = viewModel.FpsHistoryPoints;

    // A fresh view model has no history; clearing must not churn the
    // collection instance the overlay path sees on startup applies.
    viewModel.ClearFpsHistory();

    Assert.Same(initial, viewModel.FpsHistoryPoints);
    Assert.Empty(viewModel.FpsHistoryPoints);

    viewModel.Update(Snapshot(60));
    Assert.Single(viewModel.FpsHistoryPoints);

    viewModel.ClearFpsHistory();
    Assert.Empty(viewModel.FpsHistoryPoints);
  }
}
