#include "Filter.h"
#include <cstdlib>
#include <iostream>

void check(bool condition, const char* name) {
    if (!condition) {
        std::cerr << "FAIL: " << name << '\n';
        std::exit(1);
    }
}

vr::DriverPose_t pose(double x = 0, double angle = 0) {
    vr::DriverPose_t p{};
    p.deviceIsConnected = p.poseIsValid = true;
    p.result = vr::TrackingResult_Running_OK;
    p.vecPosition[0] = x;
    p.qRotation = {std::cos(angle / 2), 0, 0, std::sin(angle / 2)};
    return p;
}

int main() {
    check(smooth::Alpha(.01, 0) == 1, "zero bypass");
    check(std::abs(smooth::Alpha(.01, 100) - (1 - std::exp(-.1))) < 1e-12, "base time constant");
    check(smooth::Alpha(.01, 1e12) > 0 && smooth::Alpha(.01, 1e12) < 1e-9, "uncapped smoothing");

    smooth::Filter fixed;
    auto step = pose();
    fixed.Apply(step, 0, 100, 100, false);
    step = pose(1, 1);
    fixed.Apply(step, .01, 100, 100, false);
    double expected = smooth::Alpha(.01, 100);
    check(std::abs(step.vecPosition[0] - expected) < 1e-12, "fixed position uses configured time constant");
    check(std::abs(2 * std::atan2(step.qRotation.z, step.qRotation.w) - expected) < 1e-12,
          "fixed rotation uses configured time constant");

    smooth::Filter slow, fast, jitter;
    auto s = pose(), f = pose(), j = pose();
    slow.Apply(s, 0, 100, 100);
    fast.Apply(f, 0, 100, 100);
    jitter.Apply(j, 0, 100, 100);
    for (int i = 1; i <= 80; ++i) {
        double t = i * .01;
        s = pose(.02 * t, .10 * t);
        f = pose(1.5 * t, 8 * t);
        j = pose(i % 2 ? .001 : -.001, i % 2 ? .005 : -.005);
        slow.Apply(s, t, 100, 100);
        fast.Apply(f, t, 100, 100);
        jitter.Apply(j, t, 100, 100);
    }
    check((.016 - s.vecPosition[0]) / .02 > .075, "slow position retains smoothing");
    check((.08 - 2 * std::atan2(s.qRotation.z, s.qRotation.w)) / .1 > .075, "slow rotation retains smoothing");
    check((1.2 - f.vecPosition[0]) / 1.5 < .02, "fast position follows with less lag");
    auto lag = smooth::AngularVelocity(f.qRotation, pose(0, 6.4).qRotation, 1);
    check(std::abs(lag[2]) / 8 < .025, "fast rotation follows with less lag");
    check(std::abs(j.vecPosition[0]) < .00012 && std::abs(j.qRotation.z) < .0003, "still tracker jitter is attenuated");
    check(std::abs(f.vecVelocity[0] - 1.5) < .01 && std::abs(f.vecAngularVelocity[2] - 8) < .02,
          "output velocities follow filtered movement");

    smooth::Filter bypass;
    auto p = pose();
    bypass.Apply(p, 0, 0, 0);
    p = pose(4, .25);
    auto originalRotation = p.qRotation;
    p.vecVelocity[0] = 12;
    p.vecAngularAcceleration[2] = 7;
    bypass.Apply(p, .01, 0, 0);
    check(p.vecPosition[0] == 4 && p.vecVelocity[0] == 12 && p.qRotation.z == originalRotation.z &&
          p.vecAngularAcceleration[2] == 7, "exact bypass");

    p.poseIsValid = false;
    fast.Apply(p, .81, 100, 100);
    p = pose(8, .5);
    fast.Apply(p, .82, 100, 100);
    check(p.vecPosition[0] == 8 && fast.linearVelocity[0] == 0 && fast.angularVelocity[2] == 0, "recovery reset");
    p = pose(10, 1);
    fast.Apply(p, 2, 100, 100);
    check(p.vecPosition[0] == 10, "gap reset");

    smooth::Filter nanStart;
    auto n = pose();
    n.vecVelocity[0] = n.vecAngularVelocity[2] = std::nan("");
    nanStart.Apply(n, 0, 100, 100);
    for (int i = 1; i <= 5; ++i) {
        n = pose(.001 * i, .001 * i);
        n.vecVelocity[0] = .1;
        n.vecAngularVelocity[2] = .1;
        nanStart.Apply(n, i * .01, 100, 100);
        check(std::isfinite(n.vecVelocity[0]) && std::isfinite(n.vecAngularVelocity[2]), "NaN start velocity recovers");
    }

    auto q = smooth::Slerp({1, 0, 0, 0}, {-1, 0, 0, 0}, .5);
    check(q.w == 1 && smooth::AngularVelocity(q, {-1, 0, 0, 0}, .01)[2] == 0, "quaternion sign flip");
    std::cout << "All smoothing checks passed\n";
}
