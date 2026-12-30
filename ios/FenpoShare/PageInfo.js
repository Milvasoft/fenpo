// Safari runs this in the page that is being shared, before the share sheet opens. It tells Fenpo the page's
// address and how far its video is (SharedPage.swift), nothing else about the page.
var FenpoPageInfo = function () {};

FenpoPageInfo.prototype = {
    run: function (parameters) {
        var result = { url: document.URL };
        try {
            var video = this.video();
            if (video) {
                result.position = video.currentTime;
                result.duration = video.duration;
            }
        } catch (error) {
            // The address alone is enough.
        }
        parameters.completionFunction(result);
    },

    // The largest video that has begun. An advertisement in front of one has a time of its own, which is not the video's.
    video: function () {
        if (document.querySelector(".ad-showing")) {
            return null;
        }
        var best = null;
        var bestArea = 0;
        var videos = document.querySelectorAll("video");
        for (var i = 0; i < videos.length; i++) {
            var video = videos[i];
            var area = video.clientWidth * video.clientHeight;
            // A live stream has no end (Infinity).
            if (video.currentTime > 0 && isFinite(video.duration) && area > bestArea) {
                best = video;
                bestArea = area;
            }
        }
        return best;
    }
};

var ExtensionPreprocessingJS = new FenpoPageInfo();
