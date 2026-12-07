package kr.featherx.calendar.core

import java.math.BigDecimal

/**
 * 가벼운 JSON 읽기·쓰기 (외부 라이브러리 없이).
 * 객체는 LinkedHashMap(순서 유지), 배열은 ArrayList, 정수는 Long, 소수는 Double.
 * 쓸 때 null 값은 뺌 (PC 쪽 System.Text.Json 'WhenWritingNull'과 같은 모양)
 */
object Json {
    fun parse(text: String): Any? {
        val p = Parser(text)
        p.ws()
        val v = p.value()
        p.ws()
        if (p.i != text.length) throw IllegalArgumentException("JSON 끝에 남은 글자 (${p.i})")
        return v
    }

    @Suppress("UNCHECKED_CAST")
    fun obj(text: String): MutableMap<String, Any?> =
        parse(text) as? MutableMap<String, Any?> ?: throw IllegalArgumentException("JSON 객체가 아님")

    @Suppress("UNCHECKED_CAST")
    fun arr(text: String): MutableList<Any?> =
        parse(text) as? MutableList<Any?> ?: throw IllegalArgumentException("JSON 배열이 아님")

    fun write(v: Any?): String = StringBuilder().also { w(it, v, false) }.toString()

    /** 비교용: 키를 정렬하고 숫자를 한 모양으로 */
    fun canonical(v: Any?): String = StringBuilder().also { w(it, v, true) }.toString()

    @Suppress("UNCHECKED_CAST")
    fun deepCopy(v: Any?): Any? = when (v) {
        is Map<*, *> -> LinkedHashMap<String, Any?>().also { m -> v.forEach { (k, x) -> m[k as String] = deepCopy(x) } }
        is List<*> -> ArrayList<Any?>(v.size).also { l -> v.forEach { l.add(deepCopy(it)) } }
        else -> v
    }

    private fun w(sb: StringBuilder, v: Any?, canon: Boolean) {
        when (v) {
            null -> sb.append("null")
            is String -> str(sb, v)
            is Boolean -> sb.append(if (v) "true" else "false")
            is Int, is Long, is Short, is Byte -> {
                if (canon) sb.append(BigDecimal.valueOf((v as Number).toLong()).stripTrailingZeros().toPlainString())
                else sb.append(v.toString())
            }
            is Double, is Float -> {
                val d = (v as Number).toDouble()
                require(!d.isNaN() && !d.isInfinite()) { "JSON에 쓸 수 없는 수" }
                val bd = BigDecimal.valueOf(d)
                sb.append(if (canon) bd.stripTrailingZeros().toPlainString() else if (d == Math.rint(d) && Math.abs(d) < 1e15) d.toLong().toString() else bd.toPlainString())
            }
            is Map<*, *> -> {
                sb.append('{')
                var first = true
                val keys = if (canon) v.keys.map { it as String }.sorted() else v.keys.map { it as String }
                for (k in keys) {
                    val x = v[k] ?: continue
                    if (!first) sb.append(',')
                    first = false
                    str(sb, k)
                    sb.append(':')
                    w(sb, x, canon)
                }
                sb.append('}')
            }
            is Iterable<*> -> {
                sb.append('[')
                var first = true
                for (x in v) {
                    if (!first) sb.append(',')
                    first = false
                    w(sb, x, canon)
                }
                sb.append(']')
            }
            else -> str(sb, v.toString())
        }
    }

    private fun str(sb: StringBuilder, s: String) {
        sb.append('"')
        for (c in s) {
            when (c) {
                '"' -> sb.append("\\\"")
                '\\' -> sb.append("\\\\")
                '\n' -> sb.append("\\n")
                '\r' -> sb.append("\\r")
                '\t' -> sb.append("\\t")
                '\b' -> sb.append("\\b")
                '\u000C' -> sb.append("\\f")
                else -> if (c < ' ') sb.append(String.format("\\u%04x", c.code)) else sb.append(c)
            }
        }
        sb.append('"')
    }

    private class Parser(val s: String) {
        var i = 0

        fun ws() {
            while (i < s.length && (s[i] == ' ' || s[i] == '\n' || s[i] == '\r' || s[i] == '\t' || s[i] == '﻿')) i++
        }

        fun value(): Any? {
            if (i >= s.length) throw IllegalArgumentException("JSON이 끝남")
            return when (val c = s[i]) {
                '{' -> obj()
                '[' -> arr()
                '"' -> string()
                't' -> lit("true", true)
                'f' -> lit("false", false)
                'n' -> lit("null", null)
                else -> if (c == '-' || c in '0'..'9') num() else throw IllegalArgumentException("알 수 없는 글자 '$c' ($i)")
            }
        }

        private fun lit(word: String, v: Any?): Any? {
            if (!s.startsWith(word, i)) throw IllegalArgumentException("잘못된 값 ($i)")
            i += word.length
            return v
        }

        private fun obj(): MutableMap<String, Any?> {
            val m = LinkedHashMap<String, Any?>()
            i++
            ws()
            if (i < s.length && s[i] == '}') { i++; return m }
            while (true) {
                ws()
                val k = string()
                ws()
                if (i >= s.length || s[i] != ':') throw IllegalArgumentException("':' 없음 ($i)")
                i++
                ws()
                m[k] = value()
                ws()
                if (i >= s.length) throw IllegalArgumentException("객체가 끝나지 않음")
                if (s[i] == ',') { i++; continue }
                if (s[i] == '}') { i++; return m }
                throw IllegalArgumentException("',' 또는 '}' 없음 ($i)")
            }
        }

        private fun arr(): MutableList<Any?> {
            val l = ArrayList<Any?>()
            i++
            ws()
            if (i < s.length && s[i] == ']') { i++; return l }
            while (true) {
                ws()
                l.add(value())
                ws()
                if (i >= s.length) throw IllegalArgumentException("배열이 끝나지 않음")
                if (s[i] == ',') { i++; continue }
                if (s[i] == ']') { i++; return l }
                throw IllegalArgumentException("',' 또는 ']' 없음 ($i)")
            }
        }

        private fun string(): String {
            if (s[i] != '"') throw IllegalArgumentException("'\"' 없음 ($i)")
            i++
            val sb = StringBuilder()
            while (true) {
                if (i >= s.length) throw IllegalArgumentException("글이 끝나지 않음")
                val c = s[i++]
                when (c) {
                    '"' -> return sb.toString()
                    '\\' -> {
                        when (val e = s[i++]) {
                            '"' -> sb.append('"'); '\\' -> sb.append('\\'); '/' -> sb.append('/')
                            'b' -> sb.append('\b'); 'f' -> sb.append('\u000C'); 'n' -> sb.append('\n')
                            'r' -> sb.append('\r'); 't' -> sb.append('\t')
                            'u' -> { sb.append(s.substring(i, i + 4).toInt(16).toChar()); i += 4 }
                            else -> throw IllegalArgumentException("잘못된 이스케이프 '$e'")
                        }
                    }
                    else -> sb.append(c)
                }
            }
        }

        private fun num(): Any {
            val start = i
            if (s[i] == '-') i++
            while (i < s.length && s[i] in '0'..'9') i++
            var isDouble = false
            if (i < s.length && s[i] == '.') { isDouble = true; i++; while (i < s.length && s[i] in '0'..'9') i++ }
            if (i < s.length && (s[i] == 'e' || s[i] == 'E')) {
                isDouble = true
                i++
                if (i < s.length && (s[i] == '+' || s[i] == '-')) i++
                while (i < s.length && s[i] in '0'..'9') i++
            }
            val t = s.substring(start, i)
            if (!isDouble) t.toLongOrNull()?.let { return it }
            return t.toDouble()
        }
    }
}

// ───────────── 지도(Map)에서 값 꺼내기 ─────────────

internal fun Map<String, Any?>.str(k: String): String? = this[k] as? String
internal fun Map<String, Any?>.bool(k: String, def: Boolean = false): Boolean = this[k] as? Boolean ?: def
internal fun Map<String, Any?>.int(k: String): Int? = (this[k] as? Number)?.toInt()
internal fun Map<String, Any?>.dbl(k: String): Double? = (this[k] as? Number)?.toDouble()

@Suppress("UNCHECKED_CAST")
internal fun Map<String, Any?>.map(k: String): MutableMap<String, Any?>? = this[k] as? MutableMap<String, Any?>

@Suppress("UNCHECKED_CAST")
internal fun Map<String, Any?>.list(k: String): MutableList<Any?>? = this[k] as? MutableList<Any?>
