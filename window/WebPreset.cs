internal sealed class WebPreset
{
    public readonly string group, name, key, pinyin, url;

    WebPreset(string group, string name, string key, string pinyin, string url)
    {
        this.group = group;
        this.name = name;
        this.key = key;
        this.pinyin = pinyin;
        this.url = url;
    }

    public static readonly WebPreset[] All = {
        new WebPreset("综合搜索", "百度", "bd", "baidu", "https://www.baidu.com/s?wd={q}"),
        new WebPreset("综合搜索", "Google", "g", "guge", "https://www.google.com/search?q={q}"),
        new WebPreset("综合搜索", "Bing", "bing", "biying", "https://www.bing.com/search?q={q}"),
        new WebPreset("综合搜索", "DuckDuckGo", "ddg", "duckduckgo", "https://duckduckgo.com/?q={q}"),
        new WebPreset("视频与娱乐", "哔哩哔哩", "b", "bilibili|b站", "https://search.bilibili.com/all?keyword={q}"),
        new WebPreset("视频与娱乐", "YouTube", "yt", "youtube", "https://www.youtube.com/results?search_query={q}"),
        new WebPreset("视频与娱乐", "抖音", "dy", "douyin", "https://www.douyin.com/search/{q}"),
        new WebPreset("视频与娱乐", "小红书", "xhs", "xiaohongshu", "https://www.xiaohongshu.com/search_result?keyword={q}"),
        new WebPreset("视频与娱乐", "微博", "wb", "weibo", "https://s.weibo.com/weibo?q={q}"),
        new WebPreset("视频与娱乐", "豆瓣", "db", "douban", "https://www.douban.com/search?q={q}"),
        new WebPreset("视频与娱乐", "网易云音乐", "wy", "wangyiyunyinyue", "https://music.163.com/#/search/m/?s={q}&type=1"),
        new WebPreset("视频与娱乐", "QQ音乐", "qqy", "qqyinyue", "https://y.qq.com/n/ryqq/search?w={q}"),
        new WebPreset("视频与娱乐", "Steam", "st", "steam", "https://store.steampowered.com/search/?term={q}"),
        new WebPreset("编程与开发", "GitHub", "gh", "github", "https://github.com/search?q={q}"),
        new WebPreset("编程与开发", "Gitee", "ge", "gitee", "https://search.gitee.com/?q={q}"),
        new WebPreset("编程与开发", "CSDN", "csdn", "csdn", "https://so.csdn.net/so/search?q={q}"),
        new WebPreset("编程与开发", "掘金", "jj", "juejin", "https://juejin.cn/search?query={q}"),
        new WebPreset("编程与开发", "Stack Overflow", "so", "stackoverflow", "https://stackoverflow.com/search?q={q}"),
        new WebPreset("编程与开发", "npm", "npm", "npm", "https://www.npmjs.com/search?q={q}"),
        new WebPreset("编程与开发", "PyPI", "pip", "pypi", "https://pypi.org/search/?q={q}"),
        new WebPreset("编程与开发", "MDN", "mdn", "mdn", "https://developer.mozilla.org/zh-CN/search?q={q}"),
        new WebPreset("编程与开发", "VS Code 插件市场", "vsc", "vscodechajianshichang", "https://marketplace.visualstudio.com/search?term={q}&target=VSCode"),
        new WebPreset("知识与学习", "知乎", "zh", "zhihu", "https://www.zhihu.com/search?type=content&q={q}"),
        new WebPreset("知识与学习", "维基百科", "wiki", "weijibaike", "https://zh.wikipedia.org/w/index.php?search={q}"),
        new WebPreset("知识与学习", "百度百科", "bk", "baidubaike", "https://baike.baidu.com/search/word?word={q}"),
        new WebPreset("知识与学习", "Google 学术", "gs", "gugexueshu", "https://scholar.google.com/scholar?q={q}"),
        new WebPreset("知识与学习", "arXiv", "arx", "arxiv", "https://arxiv.org/search/?query={q}&searchtype=all"),
        new WebPreset("知识与学习", "有道词典", "yd", "youdaocidian", "https://dict.youdao.com/result?word={q}&lang=en"),
        new WebPreset("知识与学习", "Google 翻译", "fy", "gugefanyi", "https://translate.google.com/?sl=auto&tl=zh-CN&text={q}&op=translate"),
        new WebPreset("电商购物", "淘宝", "tb", "taobao", "https://s.taobao.com/search?q={q}"),
        new WebPreset("电商购物", "京东", "jd", "jingdong", "https://search.jd.com/Search?keyword={q}&enc=utf-8"),
        new WebPreset("电商购物", "闲鱼", "xy", "xianyu", "https://www.goofish.com/search?q={q}"),
        new WebPreset("电商购物", "亚马逊", "amz", "yamaxun", "https://www.amazon.com/s?k={q}"),
        new WebPreset("电商购物", "什么值得买", "smzdm", "shenmezhidemai", "https://search.smzdm.com/?s={q}"),
        new WebPreset("图片与设计", "百度图片", "bdt", "baidutupian", "https://image.baidu.com/search/index?tn=baiduimage&word={q}"),
        new WebPreset("图片与设计", "Google 图片", "gt", "gugetupian", "https://www.google.com/search?udm=2&q={q}"),
        new WebPreset("图片与设计", "Pinterest", "pin", "pinterest", "https://www.pinterest.com/search/pins/?q={q}"),
        new WebPreset("图片与设计", "Pixiv", "pix", "pixiv", "https://www.pixiv.net/tags/{q}/artworks"),
        new WebPreset("图片与设计", "花瓣", "hb", "huaban", "https://huaban.com/search?q={q}"),
        new WebPreset("图片与设计", "Unsplash", "us", "unsplash", "https://unsplash.com/s/photos/{q}"),
        new WebPreset("游戏", "3DM", "dm", "sandm", "https://so.3dmgame.com/?keyword={q}"),
        new WebPreset("游戏", "游民星空", "yx", "youminxingkong", "https://so.gamersky.com/?s={q}"),
        new WebPreset("游戏", "TapTap", "tap", "taptap", "https://www.taptap.cn/search/{q}"),
        new WebPreset("AI搜索", "Perplexity", "pp", "perplexity", "https://www.perplexity.ai/search?q={q}"),
        new WebPreset("AI搜索", "ChatGPT", "gpt", "chatgpt", "https://chatgpt.com/?hints=search&q={q}"),
    };
}
