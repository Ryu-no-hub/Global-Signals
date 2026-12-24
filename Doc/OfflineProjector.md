# Keeping unfinished projections active

The Torch plugin intercepts the final tick of the projector player-presence grace timer. An enabled, working projector with remaining blocks and a live projected grid can get another 300 frames, then eligibility is checked again. The patch does not activate a stopped projection or override Concealment, block limits or build permissions.

Only real large or small ESpES B&R blocks qualify. For each candidate compare its world position to the projected grid WorldAABB center once using squared distance. The bounding sphere covers the maximum Arcturus offset plus half-size on each axis (75 m large, 25.5 m small). This conservative test can keep a projection active outside the configured work box, even with an idle, disabled or unrelated welder. It does not change what B&R may weld.

After startup, leave a working unfinished projection near a B&R with materials, move players away and check the physical block count and preview after the presence tier changes and 10,800 frames elapse. A distant control projector should still time out. Check that the host grid remains revealed.

Run tests/OfflineProjectorTests.cs as an x64 .NET Framework console executable with references to 0Harmony, VRage.Math and netstandard. Pass the Torch folder and the built plugin DLL path. It patches the installed game method in the test process only and checks both range boundaries.
