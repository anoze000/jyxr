"""JYXR offline author tool. All outputs must be new directories."""
import argparse
from pathlib import Path
import sys
from common import Engine, compact, separate
from convert import convert, restore
from extract import extract
from revision import merge
from quality import check
from distribution import commands


def main():
    parser = argparse.ArgumentParser(description="JYXR · 语言提取、转换、还原和译文维护")
    parser.add_argument("--dll", type=Path, default=Path(__file__).parent / "bin/Debug/net11.0/Localization.dll")
    subs = parser.add_subparsers(dest="op", required=True)

    def command(op, help_text, *inputs):
        p = subs.add_parser(op, help=help_text)
        for name in inputs:
            p.add_argument(name, type=Path)
        p.add_argument("output", type=Path, help="全新输出目录")
        return p

    p = command("extract", "从内容包生成键账与可编辑分册", "source")
    p.add_argument("--tag", default="zh-Hans")
    p.add_argument("--listing", action="store_true", help="同时提取启动器展示的包名及简介")
    old = p.add_mutually_exclusive_group()
    old.add_argument("--seed", type=Path, help="同一版本已绑定的完整数据和剧情副本")
    old.add_argument("--previous", type=Path, help="上一次提取输出")
    command("convert", "在副本转换并检查结构", "source", "workspace")
    command("restore", "从转换结果逆转并核对原始字节", "converted")
    command("merge", "同一语言的三方合并", "before", "after", "base", "left", "right")
    p = command("check", "核对一个语种的翻译目录", "workspace", "source")
    p.add_argument("--tag", required=True)
    p.add_argument("--stamps", type=Path, help="翻译所依据的旧 sources.json")
    p.add_argument("--font", type=Path)
    p.add_argument("--limit", type=int, default=30, help="选项单行半角预算")
    p.add_argument("--buttons", type=Path, help="额外按钮键及其半角预算")
    p.add_argument("--confirmations", type=Path, help="同文专名等的逐键确认依据")
    p.add_argument("--observations", type=Path, help="带证据的实测记录")
    p.add_argument("--origin", choices=["原文", "机器转换", "人工", "待校对"], default="待校对")
    actions = commands(subs, command)
    actions.update(extract=extract, convert=convert, restore=restore, merge=merge, check=check)
    args = vars(parser.parse_args())
    dll, op = args.pop("dll"), args.pop("op")
    if "output" in args:
        args["output"] = separate(args.pop("output"), *(x for x in args.values() if isinstance(x, Path)))
    with Engine(dll) as engine:
        result = actions[op](engine, **args)
        print(compact(result))
        return 1 if result.get("invalid") or result.get("conflicts") else 0


if __name__ == "__main__":
    try:
        sys.exit(main())
    except (ValueError, OSError, KeyError, TypeError, StopIteration) as exc:
        sys.exit(f"未完成：{exc}")
