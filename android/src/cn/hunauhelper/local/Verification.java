package cn.hunauhelper.local;

/** One instance per connection attempt. Only the UI thread advances it. */
final class Verification {
    enum Step { OPEN, WAIT, CONFIRM, ONLINE }
    private boolean opened;
    private boolean firstPass;

    Step accept(Discovery.Result result) {
        if (!result.online) {
            firstPass = false;
            if (result.entry != null && !opened) {
                opened = true;
                return Step.OPEN;
            }
            return Step.WAIT;
        }
        if (firstPass) return Step.ONLINE;
        firstPass = true;
        return Step.CONFIRM;
    }
}
