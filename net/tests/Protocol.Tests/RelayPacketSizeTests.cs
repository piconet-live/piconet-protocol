// SPDX-License-Identifier: MPL-2.0
// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0. If a copy of the MPL was not
// distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.
using Online.Protocol;

namespace Protocol.Tests;

public sealed class RelayPacketSizeTests
{
    [Fact]
    public void OfficialPacketsForThirtySeatsStayUnderTheMtu()
    {
        var rowSize = 30 * RelayProtocol.RecordSize;
        var frames = Math.Min(RelayProtocol.MaxFramesPerPacket, RelayProtocol.MaxPayload / rowSize);
        var packet = RelayProtocol.Encode(new OfficialPacket(0, frames, 0x3FFFFFFF, new byte[frames * rowSize]));
        Assert.Equal(6, frames);
        Assert.True(packet.Length <= 1232, $"{packet.Length} bytes");
    }
}
