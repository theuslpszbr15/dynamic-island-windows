package io.github.theuslpszbr15.dynamicisland

import org.json.JSONArray
import org.json.JSONObject
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test

class ChatTest {
    @Test fun searchIgnoresCaseAndAccents() {
        assertTrue(Chat.fold("Toca uma MÚSICA").contains(Chat.fold("musica")))
        assertTrue(Chat.fold("Receita de Pão").contains(Chat.fold("RECEITA DE PAO")))
        assertEquals("acao", Chat.fold("Ação"))
    }

    @Test fun readsThePcConversation() {
        val list = JSONArray()
            .put(JSONObject().put("u", true).put("t", "oi"))
            .put(JSONObject().put("u", false).put("t", "Olá!"))
            .put(JSONObject().put("u", false).put("t", "   "))
            .put("não é objeto")
            .put(JSONObject().put("u", true).put("t", "x".repeat(LinkClient.MAX_JARVIS + 50)))
        val turns = LinkClient.parseHistory(list)
        assertEquals(listOf(PcTurn(true, "oi"), PcTurn(false, "Olá!")), turns.take(2))
        assertEquals(3, turns.size)
        assertEquals(LinkClient.MAX_JARVIS, turns[2].text.length)
    }

    @Test fun keepsAtMostTheLimit() {
        val list = JSONArray()
        repeat(LinkClient.MAX_HISTORY + 30) { list.put(JSONObject().put("u", it % 2 == 0).put("t", "m$it")) }
        assertEquals(LinkClient.MAX_HISTORY, LinkClient.parseHistory(list).size)
    }
}
