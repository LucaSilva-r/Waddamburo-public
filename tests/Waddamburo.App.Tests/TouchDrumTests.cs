using Waddamburo.Platform.Sdl;

namespace Waddamburo.App.Tests;

public sealed class TouchDrumTests
{
    // Split layout: inside a circle is that side's don, anywhere else ka by the screen's side; dragging moves and resizes.
    // Green's row along the top right, from the right: search, favourite, notices, back; a missing one closes the gap.
    [Fact]
    public void GreensButtonsShareOneRowAtTheTopRight()
    {
        var (row, right) = (TouchDrum.TopRightRow, TouchDrum.RowRight);
        try
        {
            TouchDrum.TopRightRow = true;
            TouchDrum.RowRight = 1;
            var square = TouchDrum.BackSize / (16f / 9);
            float middle(int slot) => 1 - (slot + .5f) * square;
            Assert.Equal(TouchDrum.Search, TouchDrum.Hit(middle(0), .05f, search: true, notices: true, favourite: true));
            Assert.Equal(TouchDrum.Favourite, TouchDrum.Hit(middle(1), .05f, search: true, notices: true, favourite: true));
            Assert.Equal(TouchDrum.Notices, TouchDrum.Hit(middle(2), .05f, search: true, notices: true, favourite: true));
            Assert.Equal(TouchDrum.Back, TouchDrum.Hit(middle(3), .05f, search: true, notices: true, favourite: true));
            Assert.Equal(TouchDrum.Back, TouchDrum.Hit(middle(1), .05f, notices: true));     // no search or favourite
            Assert.NotEqual(TouchDrum.Back, TouchDrum.Hit(.02f, .05f, notices: true));       // the top-left title is free
            Assert.Equal(TouchDrum.Back, TouchDrum.HitMenu(middle(0), .05f));
        }
        finally
        {
            (TouchDrum.TopRightRow, TouchDrum.RowRight) = (row, right);
        }
    }

    // Over a lane the back button is at the top centre: the corners, where a drumming thumb strays, stay drum.
    [Fact]
    public void LaneBackButtonIsAtTheTopCentre()
    {
        var centred = TouchDrum.BackCentred;
        try
        {
            TouchDrum.BackCentred = true;
            Assert.Equal(TouchDrum.Back, TouchDrum.Hit(.5f, .05f));
            Assert.NotEqual(TouchDrum.Back, TouchDrum.Hit(.02f, .05f));
            Assert.Equal(TouchDrum.Back, TouchDrum.HitMenu(.5f, .05f));
            Assert.Equal(-1, TouchDrum.HitMenu(.02f, .05f));
        }
        finally
        {
            TouchDrum.BackCentred = centred;
        }
    }

    // The single drum on another stage width: the face and its halves follow the unshifted touch (drumX), not the
    // side-shifted one the buttons use.
    [Fact]
    public void SingleDrumIgnoresTheSideShift()
    {
        var split = TouchDrum.Split;
        try
        {
            TouchDrum.Split = false;
            Assert.Equal(1, TouchDrum.Hit(.1f, .9f, drumX: .45f)); // the shifted x is the left rim, the drum's own the face
            Assert.Equal(2, TouchDrum.Hit(.1f, .9f, drumX: .55f));
            Assert.Equal(3, TouchDrum.Hit(.5f, .3f, drumX: .9f));
        }
        finally
        {
            TouchDrum.Split = split;
        }
    }

    // Tilted and lowered, the face is a flatter ellipse below the edge: its old top is now ka.
    [Fact]
    public void TiltedLoweredDrumHitsItsEllipse()
    {
        var (split, squash, lower, radius) = (TouchDrum.Split, TouchDrum.Squash, TouchDrum.Lower, TouchDrum.FaceRadius);
        try
        {
            (TouchDrum.Split, TouchDrum.FaceRadius, TouchDrum.Squash, TouchDrum.Lower) = (false, .42f, .5f, .1f);
            Assert.Equal(1, TouchDrum.Hit(.49f, .97f));  // low near the middle: the face
            Assert.Equal(0, TouchDrum.Hit(.49f, .65f));  // round, this was face; flattened and sunk, it is the rim
        }
        finally
        {
            (TouchDrum.Split, TouchDrum.Squash, TouchDrum.Lower, TouchDrum.FaceRadius) = (split, squash, lower, radius);
        }
    }

    [Fact]
    public void SplitCirclesAreDonsAndDragAround()
    {
        var (split, dons) = (TouchDrum.Split, TouchDrum.Dons);
        try
        {
            TouchDrum.Split = true;
            TouchDrum.Dons = [(.3f, .7f, .2f), (.7f, .7f, .2f)];
            Assert.Equal(1, TouchDrum.Hit(.3f, .7f));
            Assert.Equal(2, TouchDrum.Hit(.7f, .7f));
            Assert.Equal(0, TouchDrum.Hit(.45f, .3f));
            Assert.Equal(3, TouchDrum.Hit(.55f, .3f));

            TouchDrum.Grab(1, .3f, .7f);
            TouchDrum.Drag(1, .2f, .5f);
            TouchDrum.Release(1);
            Assert.Equal((.2f, .5f), (TouchDrum.Dons[0].X, TouchDrum.Dons[0].Y), new ToleranceComparer());

            var (kx, ky) = TouchDrum.Knob(1);
            TouchDrum.Grab(2, kx, ky);
            TouchDrum.Drag(2, .7f, .4f);
            Assert.Equal(.3f, TouchDrum.Dons[1].R, .001f);
        }
        finally
        {
            (TouchDrum.Split, TouchDrum.Dons) = (split, dons);
        }
    }

    private sealed class ToleranceComparer : IEqualityComparer<(float, float)>
    {
        public bool Equals((float, float) a, (float, float) b) => MathF.Abs(a.Item1 - b.Item1) < .001f && MathF.Abs(a.Item2 - b.Item2) < .001f;
        public int GetHashCode((float, float) value) => 0;
    }
}
