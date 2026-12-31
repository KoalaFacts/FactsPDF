"""Where the engine paints, in points: Chrome puts boxes and lines of text on whole CSS pixels."""
import math

PX = 4 / 3  # CSS pixels in a point


def snapped(position):
    """The nearest whole pixel to a position."""
    return math.floor(position * PX + .5 + 1e-4) / PX


def edges(start, length):
    """The painted start and length of a box: each edge rounds on its own."""
    return snapped(start), snapped(start + length) - snapped(start)


def snapped_box(x, top, width, height):
    """The painted x, top, width and height of a box."""
    (x, width), (top, height) = edges(x, width), edges(top, height)
    return x, top, width, height
